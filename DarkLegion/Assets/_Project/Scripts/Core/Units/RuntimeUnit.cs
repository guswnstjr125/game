using System.Collections.Generic;

namespace DarkLegion.Core
{
    public enum TeamType
    {
        Player,
        Enemy,
        Neutral
    }

    /// <summary>유닛별 특수 플래그 (`06` §7). Bind는 상태이상이고 Frozen은 플래그다.</summary>
    public sealed class RuntimeBattleFlags
    {
        public bool Invincible;
        public bool Untargetable;
        public bool Silenced;
        public bool Frozen;
        public bool CannotHeal;
        public bool CannotDraw;
    }

    /// <summary>플레이어·적·소환수 공통 부모 (`06` §4). 데이터(SO)와 분리된 전투 중 상태만 가진다.</summary>
    public abstract class RuntimeUnit
    {
        public string UnitId { get; }
        public string DataId { get; private set; }

        /// <summary>
        /// 진화 전이 (`RD-09` §7): 같은 개체·ID·카드 연결을 유지한 채 정의만 바꾼다. 새 정의의 기본 능력치를 쓰고
        /// 적용 중인 수정치(강화·약화)는 그대로 둔다. 현재 HP는 유지하되 새 최대 HP를 넘는 부분만 상한을 적용한다 (U09-5).
        /// </summary>
        internal void ChangeDefinition(string dataId, int maxHp, int attack, int defense)
        {
            DataId = dataId;
            MaxHP.BaseValue = maxHp;
            Attack.BaseValue = attack;
            Defense.BaseValue = defense;
            _measuredHpReason = "DefinitionCap";
            if (CurrentHP > MaxHP.FinalValue) CurrentHP = MaxHP.FinalValue;
            _measuredHpReason = null;
        }
        public TeamType Team { get; }
        /// <summary>전투 세션 범위의 전장 개체 ID (`RD-03` §4, `RD-04` §4.3). 전투 배치·등록 시 발급된다.</summary>
        public BattleEntityId? EntityId { get; internal set; }
        /// <summary>정적 정의 참조 ID (`RD-03` §4, `RD-18` §10).</summary>
        public abstract StaticContentId StaticDefinitionId { get; }

        public RuntimeStat MaxHP { get; }
        public RuntimeStat Attack { get; }
        public RuntimeStat Defense { get; }

        /// <summary>측정 관측자가 붙은 전투. 없으면 null이고 아무 일도 하지 않는다 (IMP-063 EXEC-03 PM-F01).</summary>
        internal BattleContext MeasurementContext { get; set; }
        private string _measuredHpReason;

        private int _currentHp;
        public virtual int CurrentHP
        {
            get => _currentHp;
            set
            {
                int before = _currentHp;
                _currentHp = value;
                if (MeasurementContext != null && before != value)
                    MeasurementContext.NotifyStateChange(this, BattleStateChangeKind.HpChanged, null, before, value, _measuredHpReason);
            }
        }
        /// <summary>일반분과 Enemy Phase분의 합 (`01` D-78). 직접 대입은 그 양을 일반분으로 둔다.</summary>
        public int Shield
        {
            get => _shield;
            set => Statuses.AdoptVisibleShield(value);
        }

        private int _shield;
        private int _summonHealthBonus;

        public bool IsDead { get; private set; }
        /// <summary>공식 사망 확정(`RD05-X01`)이 1회 완료되었는지. 중복 사망 확정을 방지한다.</summary>
        internal bool DeathConfirmed { get; private set; }
        /// <summary>DeathAction에 의한 전장 제거·칸 해제가 완료되었는지. 동일 개체 중복 제거를 방지한다.</summary>
        internal bool DeathResolved { get; set; }
        /// <summary>활성 JU에서 이 개체의 사망 확정(UnitDied)이 기록된 사건 순번 (`RD05-X11` 취소 진단 원인 연결).</summary>
        internal int? DeathEventSequence { get; set; }
        public bool IsTargetable => !IsDead && !Flags.Untargetable;
        public RuntimeBattleFlags Flags { get; } = new RuntimeBattleFlags();
        public StatusContainer Statuses { get; }
        public List<string> Tags { get; } = new List<string>();

        /// <summary>위치 DEF 보너스 (Front +1, `04` Position_Bonus). 슬롯 배치(#42)가 넣는다.</summary>
        public int PositionDefBonus { get; set; }
        /// <summary>전장에 놓인 라운드. 전투 시작 배치는 0 (`RD05-R12`).</summary>
        public int SpawnRound { get; set; }

        /// <summary>피해 계산에 쓰는 DEF (D-01: FinalDef + Front 보너스).</summary>
        public virtual int EffectiveDefense => Defense.FinalValue + PositionDefBonus + Statuses.TimedDefenseBonus;

        protected RuntimeUnit(string unitId, string dataId, TeamType team, int maxHp, int attack, int defense)
        {
            if (string.IsNullOrWhiteSpace(unitId))
                throw new System.ArgumentException("unitId must not be null or whitespace", nameof(unitId));
            if (string.IsNullOrWhiteSpace(dataId))
                throw new System.ArgumentException("dataId must not be null or whitespace", nameof(dataId));
            UnitId = unitId;
            DataId = dataId;
            Team = team;
            MaxHP = new RuntimeStat(maxHp);
            Attack = new RuntimeStat(attack);
            Defense = new RuntimeStat(defense);
            CurrentHP = maxHp;
            Statuses = new StatusContainer(this);
        }

        internal void SetShieldAmount(int value) => _shield = value;

        /// <summary>HP ≤ 0이 된 순간 한 번만 true. 슬롯은 DeathAction이 실행될 때까지 유지한다 (`06` §12).</summary>
        internal bool MarkDead()
        {
            if (IsDead) return false;
            IsDead = true;
            return true;
        }

        /// <summary>
        /// 공식 사망 확정(`RD05-X01`). 플레이어처럼 HP ≤ 0 시점에 이미 IsDead가 켜진 경우에도
        /// 사망 확정·DeathRecord 생성·DeathAction 등록은 개체당 정확히 1회만 수행한다.
        /// </summary>
        internal bool TryConfirmDeath()
        {
            if (DeathConfirmed) return false;
            IsDead = true;
            DeathConfirmed = true;
            return true;
        }

        internal void ApplySummonHealthBonus(int amount)
        {
            if (_summonHealthBonus != 0) return;
            _summonHealthBonus = amount;
            MaxHP.AdditiveModifier += amount;
            _measuredHpReason = "SummonBonus";
            CurrentHP += amount;
            _measuredHpReason = null;
        }

        internal void Revive(int hp, bool clearEffects)
        {
            Statuses.ClearAll(); // 부활 개체는 이전 상태·기간형 버프를 상속하지 않는다 (`RD-10` S03)
            if (clearEffects)
            {
                MaxHP.AdditiveModifier = _summonHealthBonus; // 소환 보너스는 같은 몬스터 인스턴스에 유지한다.
                MaxHP.MultiplicativeModifier = 1f;
                Attack.AdditiveModifier = 0;
                Attack.MultiplicativeModifier = 1f;
                Defense.AdditiveModifier = 0;
                Defense.MultiplicativeModifier = 1f;
                Flags.Invincible = Flags.Untargetable = Flags.Silenced = Flags.Frozen = Flags.CannotHeal = Flags.CannotDraw = false;
                if (this is RuntimeMonster monster)
                {
                    monster.GrowthStacks = 0;
                    monster.ExecuteThresholdBonus = 0;
                    monster.BonusAttacksThisTurn = 0;
                    monster.AttacksConsumedThisTurn = 0;
                    monster.InherentMultiAttackBonus = 0;
                    monster.HasImmediateAttack = false;
                }
            }
            IsDead = false;
            DeathConfirmed = false;
            DeathResolved = false;
            DeathEventSequence = null;
            _measuredHpReason = "Revive";
            CurrentHP = System.Math.Max(1, System.Math.Min(MaxHP.FinalValue, hp));
            _measuredHpReason = null;
        }

        public override string ToString() => $"{UnitId}({DataId}) HP{CurrentHP}/{MaxHP.FinalValue}";
    }

    public sealed class RuntimePlayer : RuntimeUnit
    {
        public const int DefaultMaxCrystal = 3;

        private int _currentCrystal;
        private bool _notifyingCrystalSpent;

        public int CurrentCrystal
        {
            get => _currentCrystal;
            set => _currentCrystal = System.Math.Max(0, value);
        }
        /// <summary>다음 플레이어 턴 시작(리셋 직후)에 더할 Crystal (부패한 기사, D-70). 전투가 끝나면 0.</summary>
        public int NextTurnCrystal { get; set; }

        /// <summary>융합 충전 (D-03): 런 시작 0, 최대 3, 층 이동 시 유지. 노드 3·6·9 클리어 시 +1 (런 계층이 <see cref="GainFusionCharge"/>).</summary>
        public int FusionCharge { get; set; }
        /// <summary>현재 전투에서 한 번 사용할 수 있는 3층 융합 성소 허가 (D-62).</summary>
        public bool FreeFusionAvailable { get; set; }
        /// <summary>
        /// 타락한 성배가 플레이어 Burn 안에 남겨 둔 스택 (D-90). 전투 객체에만 있고 저장하지 않는다.
        /// 다음 턴 시작에 이 만큼만 걷어 내고 Burn 2를 다시 건다. 다른 출처의 Burn은 남긴다.
        /// </summary>
        internal int CorruptChaliceBurn;

        /// <summary>플레이어 HP가 0 이하가 되는 순간 즉시 사망 확정한다 (`RD-05` `RD05-V07`, `U05-10`).</summary>
        public override int CurrentHP
        {
            get => base.CurrentHP;
            set
            {
                base.CurrentHP = value;
                if (value <= 0) MarkDead();
            }
        }

        /// <summary>충전 추가. 최대 3을 넘지 않는다.</summary>
        public void GainFusionCharge(int amount) => FusionCharge = System.Math.Min(RunSave.LegacyMaxFusionCharge, FusionCharge + amount);
        public RuntimeDeck Deck { get; }
        public string ClassId { get; }

        /// <summary>플레이어가 소유하는 효과의 클래스 권한을 상태 변경 없이 판정한다.</summary>
        public bool CanUseClassAbility(ClassAbility ability) => ClassAbilityRules.Allows(ClassId, ability);

        /// <summary>플레이어 DEF는 0 (D-01). Shield만 적용된다.</summary>
        public override int EffectiveDefense => 0;
        public override StaticContentId StaticDefinitionId => new StaticContentId(StaticContentKind.Class, DataId);

        public RuntimePlayer(string unitId, int maxHp, RuntimeDeck deck, string classId = null)
            : base(unitId, "PLAYER", TeamType.Player, maxHp, 0, 0)
        {
            if (classId != null) ClassSelectionFlow.RequireMvpClass(classId, nameof(classId));
            ClassId = classId;
            Deck = deck;
        }

        /// <summary>RD07-K01·K02: 기본 3과 예약 순증감을 합해 설정하고 예약을 비운다.</summary>
        public void ResetCrystalForTurn()
        {
            CurrentCrystal = (int)System.Math.Min(int.MaxValue, (long)DefaultMaxCrystal + NextTurnCrystal);
            NextTurnCrystal = 0;
        }

        internal bool CanPayCrystal(int cost) => !_notifyingCrystalSpent && cost >= 0 && CurrentCrystal >= cost;

        public bool TrySpendCrystal(int cost) => TrySpendCrystal(cost, null);

        internal bool TrySpendCrystal(int cost, System.Action<int, int> recordSpend)
        {
            if (!CanPayCrystal(cost)) return false;
            int before = CurrentCrystal;
            CurrentCrystal -= cost;
            if (cost > 0) recordSpend?.Invoke(before, CurrentCrystal);
            if (cost > 0 && CrystalSpent != null)
            {
                // 소비 알림 중에는 원래 행동이 아직 끝나지 않았다.
                _notifyingCrystalSpent = true;
                try
                {
                    CrystalSpent.Invoke(before, CurrentCrystal);
                }
                finally
                {
                    _notifyingCrystalSpent = false;
                }
            }
            return true;
        }

        /// <summary>카드·융합 비용으로 Crystal을 썼다 (이전 값, 이후 값). 낡은 뼈조각 (D-76).</summary>
        public event System.Action<int, int> CrystalSpent;
    }

    public sealed class RuntimeEnemy : RuntimeUnit
    {
        public bool IsBoss { get; }
        public override StaticContentId StaticDefinitionId => new StaticContentId(StaticContentKind.Enemy, DataId);
        internal int CounterDamage { get; set; }
        private int _temporaryDefense;
        private int _defenseTurns;

        internal void Fortify(int amount, int turns)
        {
            Defense.AdditiveModifier += amount - _temporaryDefense;
            _temporaryDefense = amount;
            _defenseTurns = turns;
        }

        public int ExecuteAuraTurns { get; private set; }
        private int _executeAuraStartTurn;
        private int _executeAuraThreshold;

        internal void ActivateExecuteAura(int turn, int duration, int threshold)
        {
            ExecuteAuraTurns = duration;
            _executeAuraStartTurn = turn;
            _executeAuraThreshold = threshold;
        }

        internal void ExpireExecuteAura(int turn)
        {
            if (ExecuteAuraTurns > 0 && turn > _executeAuraStartTurn) ExecuteAuraTurns--;
        }

        internal bool CanExecuteWithAura(RuntimeUnit target) =>
            ExecuteAuraTurns > 0 && !IsDead && target.Team == TeamType.Player
            && !target.IsDead && target.CurrentHP > 0
            && (long)target.CurrentHP * 100 <= (long)target.MaxHP.FinalValue * _executeAuraThreshold;

        internal void BeginEnemyTurn()
        {
            CounterDamage = 0;
            if (_defenseTurns > 0 && --_defenseTurns == 0) Fortify(0, 0);
        }
        /// <summary>이 적을 소환한 적 (Self.SummonCount 조건용).</summary>
        public RuntimeEnemy SummonedBy { get; set; }

        public RuntimeEnemy(string unitId, string dataId, int maxHp, int attack, int defense, bool isBoss)
            : base(unitId, dataId, TeamType.Enemy, maxHp, attack, defense)
        {
            IsBoss = isBoss;
            if (isBoss) Tags.Add("Boss");
        }
    }

    /// <summary>아군 소환수. 소환한 카드 인스턴스를 기억해 사망 시 버린 더미로 보낸다 (`04` §4).</summary>
    public sealed class RuntimeMonster : RuntimeUnit
    {
        public RuntimeCard SourceCard { get; }
        public bool IsToken { get; }
        /// <summary>
        /// 융합 결과 개체 (`RD-09` L01~L03): 전장 융합 결과(연결 카드 없음) 또는 손패 결과 카드의 실제 소환.
        /// 배치 라운드에는 공격하지 않으며 재료가 될 수 없고 부활 대상이 아니다.
        /// </summary>
        public bool IsFusionResult { get; internal set; }
        /// <summary>진화 단계 (`RD-09` E01·E03): 최초 배치 0, 전이마다 +1. 원래 카드에는 적지 않는다.</summary>
        public int EvolutionStage { get; internal set; }
        /// <summary>현재 단계의 생존 진행도 (E02). 전이하면 0에서 다시 시작한다.</summary>
        public int EvolutionProgress { get; internal set; }
        /// <summary>활성화가 필요한 성장 특성의 활성 여부 (A-08 어린 늑대). 같은 개체 중복 활성화 없음.</summary>
        public bool EvolutionActivated { get; internal set; }
        internal int? EvolutionActivatedRound { get; set; }
        /// <summary>같은 전장 개체에서 실제 진화 사건이 일어난 이력 (R3-D "경험").</summary>
        public bool HasEvolved { get; internal set; }
        /// <summary>마지막 생존 판정 라운드. 같은 경계의 중복 증가를 막는다 (§8 RD-19 인계).</summary>
        internal int? LastEvolutionCheckRound { get; set; }
        /// <summary>이 개체가 받은 원소 강화 (`RD-15` 원소 부여, `RD-21` DEC-03). 개체당 1회. 새 개체(재소환·부활·융합 결과)는 없음에서 시작한다.</summary>
        public ElementKind? ElementEnhancement { get; internal set; }
        /// <summary>최하급 원소 정령이 원소 변환한 라운드. 그 라운드에는 후속 강화할 수 없다 (`RD-15` 원소 부여).</summary>
        public int? ElementTransformedRound { get; internal set; }
        public override StaticContentId StaticDefinitionId =>
            new StaticContentId(IsToken ? StaticContentKind.Token : StaticContentKind.AllyMonster, DataId);
        /// <summary>몬스터 레벨. 해골 토큰은 Lv1 (`17` NEC_ACT_002). 희생 Crystal은 없다 (RD08-D06).</summary>
        public int Level { get; set; } = 1;
        public bool IsSoulbound => Tags.Contains("Soulbound");
        /// <summary>고유 다회 공격 보너스 M (0 또는 1). 턴 시작에 유지 (`RD05-N05`, F100).</summary>
        public int InherentMultiAttackBonus { get; set; }
        /// <summary>이번 플레이어 턴에 획득한 추가 공격 X. 턴 시작에 0 (`RD05-N05·N06`).</summary>
        public int BonusAttacksThisTurn { get; set; }
        /// <summary>이번 턴 소비한 공격 U (`RD05-K03`).</summary>
        public int AttacksConsumedThisTurn { get; set; }
        /// <summary>남은 공격 횟수 B+M+X−U (B=1).</summary>
        public int RemainingAttacks => System.Math.Max(0, 1 + InherentMultiAttackBonus + BonusAttacksThisTurn - AttacksConsumedThisTurn);
        /// <summary>등장 라운드와 무관하게 기본 공격 자격 (`RD05-N08`).</summary>
        public bool HasImmediateAttack { get; set; }
        /// <summary>
        /// 레거시: M+X (B를 제외한 추가분). 기존 카드·테스트 호환용.
        /// set 시 M을 유지하고 X = max(0, value − M)으로 둔다.
        /// </summary>
        public int ExtraActionsThisTurn
        {
            get => InherentMultiAttackBonus + BonusAttacksThisTurn;
            set => BonusAttacksThisTurn = System.Math.Max(0, value - InherentMultiAttackBonus);
        }
        /// <summary>현재 라운드에서 기본 공격 자격이 있는지 (`RD05-R10`).</summary>
        public bool CanBasicAttack(int currentRound) =>
            !IsInNoAttackRound(currentRound)
            && (HasImmediateAttack || SpawnRound < currentRound);
        /// <summary>
        /// 즉시 공격·추가 공격과 무관하게 공격하지 않는 라운드: 부활 라운드 (`RD08-Z05`) 또는 융합 결과의 실제 배치 라운드 (`RD-09` L02, PM-02).
        /// </summary>
        internal bool IsInNoAttackRound(int currentRound) =>
            IsInReviveRound(currentRound) || (IsFusionResult && SpawnRound >= currentRound);
        /// <summary>부활 라운드인지 (`RD08-Z05`). 이 라운드에는 기본 공격과 카드 효과의 추가 공격을 모두 하지 않는다.</summary>
        internal bool IsInReviveRound(int currentRound) => RevivedRound.HasValue && RevivedRound.Value >= currentRound;
        /// <summary>
        /// 부활 라운드 (`RD08-Z05`). 그 라운드에는 즉시 공격 능력이 있어도 기본 공격 자격이 없다 (추가 공격 포함). 다음 라운드부터 일반 규칙.
        /// </summary>
        public int? RevivedRound { get; internal set; }
        /// <summary>공격 1회 소비. 남은 횟수가 없으면 false.</summary>
        public bool TryConsumeAttack()
        {
            if (RemainingAttacks <= 0) return false;
            AttacksConsumedThisTurn++;
            return true;
        }
        internal int ExecuteThresholdBonus { get; set; }
        /// <summary>누적형 효과의 쌓인 횟수 (망령 전사 등, 상한 판정용). 전투 동안 유지.</summary>
        public int GrowthStacks { get; set; }
        internal SlotPosition? LastDeathPosition { get; set; }
        public bool ArchangelRevivalUsed { get; internal set; }
        /// <summary>공식 직접 공격 후 특성 (TK03 역병 해골, IMP-082 D-03). 공식 토큰 생성 때만 채운다.</summary>
        internal OfficialAllyAttackTrait OfficialAttackTrait { get; set; }
        /// <summary>그 특성의 개체별 라운드 성공 수와 그 라운드 (새 개체는 0부터, 라운드가 바뀌면 초기화).</summary>
        internal int OfficialTraitRound { get; set; }
        internal int OfficialTraitRoundSuccesses { get; set; }
        /// <summary>공식 몬스터 특성 효과 ID 선언 (IMP-090·IMP-044 인수). 비어 있지 않으면 무특성이 아니다.</summary>
        internal HashSet<string> OfficialDeclaredTraits { get; } = new HashSet<string>(System.StringComparer.Ordinal);
        /// <summary>카드가 부여한 특성 (IMP-088 피의 낙인): 효과 ID → 부여받은 개체 ID. 다른 개체(부활 등)에는 해당하지 않는다.</summary>
        internal Dictionary<string, BattleEntityId> OfficialGrantedTraits { get; } = new Dictionary<string, BattleEntityId>(System.StringComparer.Ordinal);
        /// <summary>F1 `OncePerEntity` 적용 기록 (효과 ID@개체 순번). 같은 개체의 성장 뒤에도 유지, 새 개체는 없음에서 시작.</summary>
        internal HashSet<string> OfficialOncePerEntity { get; } = new HashSet<string>(System.StringComparer.Ordinal);
        /// <summary>공식 몬스터 특성 상태 (IMP-090): 정의 묶음·사전 선택·개체별 한도. 새 개체는 새 상태다.</summary>
        internal OfficialMonsterTraitState OfficialTraitState { get; set; }

        public RuntimeMonster(string unitId, string dataId, int maxHp, int attack, int defense, RuntimeCard sourceCard, bool isToken = false)
            : base(unitId, dataId, TeamType.Player, maxHp, attack, defense)
        {
            SourceCard = sourceCard;
            IsToken = isToken;
        }
    }
}
