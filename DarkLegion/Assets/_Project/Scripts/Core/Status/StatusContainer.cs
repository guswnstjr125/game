using System.Collections.Generic;

namespace DarkLegion.Core
{
    /// <summary>상태이상 8종 (`12` Status_Master).</summary>
    public enum StatusType
    {
        Burn,
        Poison,
        Weak,
        Vulnerable,
        Shield,
        Taunt,
        Bind,
        Stun
    }

    /// <summary>
    /// 유닛 하나의 상태이상 (`11` §1). 값의 뜻은 종류마다 다르다:
    /// Burn·Poison = 스택(최대 20, D-08), Weak·Vulnerable·Bind·Stun = 남은 턴, Taunt = 있음(1), Shield = 일반분과 Enemy Phase분의 합 (D-78).
    /// </summary>
    public sealed class StatusContainer
    {
        public const int MaxDotStacks = 20;
        public const int MaxShield = 99;

        private readonly RuntimeUnit _owner;
        private readonly Dictionary<StatusType, int> _values = new Dictionary<StatusType, int>();
        // Enemy Phase·턴 종료 처리 중에 걸린 지속형 상태는 그 턴 종료에 줄이지 않는다.
        // 안 그러면 적이 건 Stun(1턴)이 같은 턴 종료에 사라져 효과가 없다 (`01` D-57).
        private readonly HashSet<StatusType> _skipNextExpiry = new HashSet<StatusType>();
        // 보이는 Shield는 둘의 합이고 상한 99도 합에 적용한다 (`01` D-78).
        private int _normalShield;
        private int _enemyPhaseShield;
        // 상태 수명 식별 (`RD-10` S01): 갱신은 같은 키, 완전 제거 뒤 재부여는 새 키. 번호는 재사용하지 않는다.
        private readonly Dictionary<StatusType, int> _lifetimes = new Dictionary<StatusType, int>();
        private int _lastLifetime;
        private BattleContext _journal; // 상태 변경 사건을 남길 전투
        private readonly List<TimedAttackBuff> _attackBuffs = new List<TimedAttackBuff>();
        // 기간형 DEF 버프 (IMP-088 `DefAdd` RoundEnd, `RD-18` §6.10 D-1). ATK 버프와 같은 수명·동일 정의 규칙.
        private readonly List<TimedAttackBuff> _defenseBuffs = new List<TimedAttackBuff>();
        // Burn·Poison 스택의 부여 측 기록 (IMP-033B A-02). 피해·수명·사건에는 쓰지 않는다.
        private readonly Dictionary<StatusType, DotAttributionLedger> _dotAttribution = new Dictionary<StatusType, DotAttributionLedger>();
        private StatusSource _pendingDotSource;
        private int _lastDotRecordOrder;
        private int _measuredPoisonBonus; // 관측자 전달용: 이번 Poison 부여에 RD17-N06이 더한 양

        private sealed class TimedAttackBuff
        {
            public string DefinitionId;
            public int Amount;
            public int Rounds;
            public bool SkipNextExpiry;
            public int Key;
        }

        public StatusContainer(RuntimeUnit owner)
        {
            _owner = owner;
        }

        public int Stacks(StatusType type)
        {
            if (type == StatusType.Shield) return _owner.Shield;
            return _values.TryGetValue(type, out int v) ? v : 0;
        }

        public bool Has(StatusType type) => Stacks(type) > 0;

        /// <summary>Shield 두 구획의 현재 양 (조회 전용, IMP-063 EXEC-03 PM-F01).</summary>
        internal int NormalShield => _normalShield;
        internal int EnemyPhaseShield => _enemyPhaseShield;

        /// <summary>직접 공격 자격. Bind·Stun이 막는다. 반격은 이 값을 보지 않는다 (`RD-10` A01).</summary>
        public bool CanDirectAttack => !Has(StatusType.Bind) && !Has(StatusType.Stun);

        /// <summary>직접 공격 외 능동 행동 자격. Stun만 막는다 (`RD-10` A01).</summary>
        public bool CanUseAbility => !Has(StatusType.Stun);

        /// <summary>지금 걸려 있는 상태의 수명 식별 번호. 없으면 0.</summary>
        public int LifetimeKey(StatusType type) => _lifetimes.TryGetValue(type, out int key) ? key : 0;

        /// <summary>기간형 ATK 버프의 합.</summary>
        public int TimedAttackBonus
        {
            get
            {
                int sum = 0;
                foreach (var buff in _attackBuffs) sum += buff.Amount;
                return sum;
            }
        }

        /// <summary>기간형 DEF 버프의 합.</summary>
        public int TimedDefenseBonus
        {
            get
            {
                int sum = 0;
                foreach (var buff in _defenseBuffs) sum += buff.Amount;
                return sum;
            }
        }

        /// <summary>기간형 버프를 능력치 내역에 하나씩 더한다. 조회만 한다.</summary>
        internal void AddTimedParts(List<StatPartView> parts, bool attack)
        {
            foreach (var buff in attack ? _attackBuffs : _defenseBuffs)
                parts.Add(new StatPartView { Kind = StatPartKind.Timed, Amount = buff.Amount, DefinitionId = buff.DefinitionId, Rounds = buff.Rounds });
        }

        /// <summary>같은 정의의 기간형 ATK 버프가 걸려 있는지 (`ActiveSameDefinition`). 조회만 한다.</summary>
        internal bool HasTimedAttackBuff(string definitionId) => _attackBuffs.Exists(b => b.DefinitionId == definitionId);

        /// <summary>같은 정의의 기간형 DEF 버프가 걸려 있는지 (`ActiveSameDefinition`). 조회만 한다.</summary>
        internal bool HasTimedDefenseBuff(string definitionId) => _defenseBuffs.Exists(b => b.DefinitionId == definitionId);

        /// <summary>기간형 DEF 버프. 같은 정의가 이미 걸려 있으면 거절한다 (중첩·갱신 없음).</summary>
        internal bool AddTimedDefenseBuff(string definitionId, int amount, int rounds, BattleContext context)
        {
            if (_defenseBuffs.Exists(b => b.DefinitionId == definitionId)) return false;
            _journal = context;
            var buff = new TimedAttackBuff
            {
                DefinitionId = definitionId, Amount = amount, Rounds = rounds, Key = ++_lastLifetime,
                SkipNextExpiry = context.State == BattleState.EnemyPhase || context.State == BattleState.TurnEnd
            };
            _defenseBuffs.Add(buff);
            Notify($"DefBuff:{definitionId}#{buff.Key}", "Grant", amount, TimedDefenseBonus, false);
            _owner.MeasurementContext?.NotifyStateChange(_owner, BattleStateChangeKind.TimedDefenseGained, null, 0, amount, definitionId);
            return true;
        }

        /// <summary>같은 정의가 이미 걸려 있으면 거절한다 (`RD-21` T21-09).</summary>
        internal bool AddTimedAttackBuff(string definitionId, int amount, int rounds, BattleContext context)
        {
            if (_attackBuffs.Exists(b => b.DefinitionId == definitionId)) return false;
            _journal = context;
            var buff = new TimedAttackBuff
            {
                DefinitionId = definitionId, Amount = amount, Rounds = rounds, Key = ++_lastLifetime,
                SkipNextExpiry = context.State == BattleState.EnemyPhase || context.State == BattleState.TurnEnd
            };
            _attackBuffs.Add(buff);
            Notify($"AtkBuff:{definitionId}#{buff.Key}", "Grant", amount, TimedAttackBonus, false);
            return true;
        }

        /// <summary>
        /// 상태 부여. 스택형은 더하고(상한에서 자름), 지속형은 남은 턴과 새 턴 중 큰 값으로 갱신한다.
        /// 죽은 유닛에는 걸리지 않는다. 걸렸으면 true.
        /// </summary>
        public bool Apply(StatusType type, int amount, BattleContext context) =>
            Apply(type, amount, context, StatusSource.Unattributed);

        /// <summary>부여 측을 함께 남기는 적용. 수치·순서·사건은 3인수 적용과 같다 (IMP-033B A-02).</summary>
        internal bool Apply(StatusType type, int amount, BattleContext context, StatusSource source)
        {
            if (amount <= 0) return false;
            if (_owner.IsDead)
            {
                context?.RecordInvalidTarget($"ApplyStatus:{type}", _owner);
                return false;
            }
            if (context != null && context.TryNegatePlayerStatus(_owner, type)) return false;
            if (context != null) _journal = context;
            int before = Stacks(type);
            switch (type)
            {
                case StatusType.Shield:
                    AddShield(amount, context != null && context.State == BattleState.EnemyPhase);
                    Changed(type, before, before == 0 ? "New" : "Stack");
                    if (context != null) OfficialRelicEffects.NoteShieldGrant(context, _owner);
                    return true;
                case StatusType.Burn:
                case StatusType.Poison:
                    int oldStacks = Stacks(type);
                    int requested = amount;
                    if (type == StatusType.Poison && context != null)
                        amount = OfficialRelicEffects.AdjustPoisonGrant(context, _owner, amount);
                    // 상한 20에 걸린 스택에는 이름표가 없다. 유물 몫은 실제로 늘어난 스택 가운데 요청분을 넘은 것뿐이다.
                    _measuredPoisonBonus = System.Math.Max(0, System.Math.Min(MaxDotStacks, oldStacks + amount) - oldStacks - requested);
                    _values[type] = System.Math.Min(MaxDotStacks, oldStacks + amount);
                    _pendingDotSource = source;
                    try { Changed(type, before, before == 0 ? "New" : "Stack"); }
                    finally
                    {
                        _pendingDotSource = StatusSource.Unattributed;
                        _measuredPoisonBonus = 0;
                    }
                    if (type == StatusType.Burn && _owner is RuntimeEnemy && _values[type] > oldStacks && context != null)
                        MonsterEffects.OnEnemyBurnApplied(context);
                    if (_values[type] > oldStacks) NoteTrapCondition(type, context);
                    return true;
                case StatusType.Taunt:
                    _values[type] = 1;
                    Changed(type, before, "New");
                    return true;
                default:
                    if (amount <= before) return true; // 같거나 짧은 재부여는 기간·유예 표식·사건을 바꾸지 않는다 (S02)
                    _values[type] = amount;
                    Changed(type, before, before == 0 ? "New" : "Refresh");
                    if (context != null && (context.State == BattleState.EnemyPhase || context.State == BattleState.TurnEnd))
                    {
                        _skipNextExpiry.Add(type);
                    }
                    NoteTrapCondition(type, context);
                    return true;
            }
        }

        /// <summary>적에게 상태가 실제로 늘었을 때만 함정 조건을 알린다. 상한·짧은 재부여로 늘지 않았으면 부르지 않는다.</summary>
        private void NoteTrapCondition(StatusType type, BattleContext context)
        {
            if (_owner is RuntimeEnemy enemy) context?.Traps.OnEnemyStatusApplied(enemy, type);
        }

        internal void ConsumeBurn(int amount)
        {
            if (amount <= 0) return;
            int before = Stacks(StatusType.Burn);
            int rest = before - amount;
            if (rest <= 0) Remove(StatusType.Burn);
            else
            {
                _values[StatusType.Burn] = rest;
                Changed(StatusType.Burn, before, "Consume");
            }
            ClampCorruptChaliceBurn();
        }

        public void Remove(StatusType type)
        {
            int before = Stacks(type);
            if (type == StatusType.Shield)
            {
                _normalShield = 0;
                _enemyPhaseShield = 0;
                WriteShield();
            }
            _values.Remove(type);
            _skipNextExpiry.Remove(type);
            Changed(type, before, "Remove");
            if (type == StatusType.Burn) ClampCorruptChaliceBurn();
        }

        /// <summary>사망 기록 스냅샷용: 현재 활성 상태이상(스택 > 0) 사본을 반환한다 (`RD05-X02`).</summary>
        internal Dictionary<StatusType, int> Snapshot()
        {
            var snap = new Dictionary<StatusType, int>();
            foreach (var kv in _values)
            {
                if (kv.Value > 0) snap[kv.Key] = kv.Value;
            }
            int shield = _normalShield + _enemyPhaseShield;
            if (shield > 0) snap[StatusType.Shield] = shield;
            return snap;
        }

        /// <summary>
        /// 라운드 종료 만료: 이번 틱에 실제로 적용됐고 같은 수명으로 남은 Burn만 −1, 일반 Shield 제거, 지속형 −1 (`RD-10` T01·T02).
        /// </summary>
        internal void ExpireAtTurnEnd(int tickedBurnKey)
        {
            if (tickedBurnKey != 0 && LifetimeKey(StatusType.Burn) == tickedBurnKey) Decrement(StatusType.Burn);
            int shieldBefore = _owner.Shield;
            _normalShield = 0;
            WriteShield();
            Changed(StatusType.Shield, shieldBefore, "Expire");
            for (int i = _attackBuffs.Count - 1; i >= 0; i--)
            {
                var buff = _attackBuffs[i];
                if (buff.SkipNextExpiry) buff.SkipNextExpiry = false;
                else if (--buff.Rounds <= 0)
                {
                    _attackBuffs.RemoveAt(i);
                    Notify($"AtkBuff:{buff.DefinitionId}#{buff.Key}", "Expire", -buff.Amount, TimedAttackBonus, false);
                }
            }
            for (int i = _defenseBuffs.Count - 1; i >= 0; i--)
            {
                var buff = _defenseBuffs[i];
                if (buff.SkipNextExpiry) buff.SkipNextExpiry = false;
                else if (--buff.Rounds <= 0)
                {
                    _defenseBuffs.RemoveAt(i);
                    Notify($"DefBuff:{buff.DefinitionId}#{buff.Key}", "Expire", -buff.Amount, TimedDefenseBonus, false);
                    _owner.MeasurementContext?.NotifyStateChange(_owner, BattleStateChangeKind.TimedDefenseExpired, null, buff.Amount, 0, buff.DefinitionId);
                }
            }
            foreach (var type in Durations)
            {
                if (_skipNextExpiry.Remove(type)) continue;
                Decrement(type);
            }
        }

        /// <summary>전투 종료: Poison을 포함해 전부 지운다 (D-08).</summary>
        internal void ClearAll()
        {
            _owner.MeasurementContext?.NotifyStateChange(_owner, BattleStateChangeKind.StatusesCleared, null, _owner.Shield, 0, "ClearAll");
            _values.Clear();
            _skipNextExpiry.Clear();
            _lifetimes.Clear();
            _attackBuffs.Clear();
            _defenseBuffs.Clear();
            _dotAttribution.Clear();
            _journal = null;
            _normalShield = 0;
            _enemyPhaseShield = 0;
            _owner.SetShieldAmount(0);
            if (_owner is RuntimePlayer player) player.CorruptChaliceBurn = 0;
        }

        /// <summary>다음 턴이 시작되면 지난 Enemy Phase분은 그 턴의 일반분이 된다 (D-78).</summary>
        internal void PromoteEnemyPhaseShield()
        {
            int moved = _enemyPhaseShield;
            _normalShield += _enemyPhaseShield;
            _enemyPhaseShield = 0;
            WriteShield();
            // 합계는 그대로지만 구획이 바뀐다 (`RD-10` T02, RD-19 Shield 두 구획). 변화량 0, 구획은 상세 코드에 남긴다.
            if (moved > 0)
            {
                Notify($"Shield#{LifetimeKey(StatusType.Shield)}", "Promote", 0, _owner.Shield, true);
                Measure(StatusType.Shield, _owner.Shield, _owner.Shield, "Promote");
            }
        }

        /// <summary>
        /// 피해를 일반분부터 흡수하고, 일반분이 0이면 Enemy Phase분을 깎는다 (D-78). 흡수한 양을 반환한다.
        /// </summary>
        public int Absorb(int damage)
        {
            if (damage <= 0) return 0;
            int shieldBefore = _owner.Shield;
            int fromNormal = damage < _normalShield ? damage : _normalShield;
            _normalShield -= fromNormal;
            int rest = damage - fromNormal;
            int fromEnemyPhase = rest < _enemyPhaseShield ? rest : _enemyPhaseShield;
            _enemyPhaseShield -= fromEnemyPhase;
            WriteShield();
            Changed(StatusType.Shield, shieldBefore, "Absorb"); // HP 피해는 피해 사건, 흡수한 Shield는 상태 사건 (중복 없음)
            return fromNormal + fromEnemyPhase;
        }

        private void AddShield(int amount, bool enemyPhase)
        {
            int room = MaxShield - (_normalShield + _enemyPhaseShield);
            if (room < 0) room = 0;
            int gain = amount < room ? amount : room;
            if (enemyPhase) _enemyPhaseShield += gain;
            else _normalShield += gain;
            WriteShield();
        }

        /// <summary>보이는 양을 일반분으로 바꾼다. 테스트가 Shield 속성에 직접 넣는 경우다.</summary>
        internal void AdoptVisibleShield(int value)
        {
            _normalShield = value;
            _enemyPhaseShield = 0;
            int before = _owner.Shield;
            _owner.SetShieldAmount(value);
            if (before != value) Measure(StatusType.Shield, before, value, "Adopt");
        }

        private void WriteShield()
        {
            _owner.SetShieldAmount(_normalShield + _enemyPhaseShield);
        }

        private static readonly StatusType[] Durations = { StatusType.Weak, StatusType.Vulnerable, StatusType.Bind, StatusType.Stun };

        private void Decrement(StatusType type)
        {
            int v = Stacks(type);
            if (v <= 0) return;
            if (v == 1) _values.Remove(type);
            else _values[type] = v - 1;
            Changed(type, v, type == StatusType.Burn ? "Decay" : "Expire");
            if (type == StatusType.Burn) ClampCorruptChaliceBurn();
        }

        /// <summary>수명 번호를 갱신하고, 값이 실제로 바뀌었으면 판정 단위 안에서 상태 사건을 남긴다 (`RD-10` S01·§10).</summary>
        private void Changed(StatusType type, int before, string reason)
        {
            int after = Stacks(type);
            TrackDotAttribution(type, before, after);
            int key = LifetimeKey(type);
            int shownKey = key;
            if (after > 0 && key == 0) _lifetimes[type] = shownKey = ++_lastLifetime;
            else if (after == 0) _lifetimes.Remove(type);
            if (after != before)
            {
                Notify($"{type}#{shownKey}", reason, after - before, after, type == StatusType.Shield);
                Measure(type, before, after, reason);
            }
        }

        /// <summary>실제로 일어난 변화를 관측자에게 알린다. 관측자가 없으면 아무 일도 하지 않는다 (IMP-063 EXEC-03 PM-F01).</summary>
        private void Measure(StatusType type, int before, int after, string reason)
        {
            _owner.MeasurementContext?.NotifyStateChange(_owner, BattleStateChangeKind.StatusChanged, type, before, after, reason,
                _measuredPoisonBonus, _measuredPoisonBonus > 0
                    ? new BattleMeasurementSource(BattleMeasurementSourceKind.Relic, RelicIds.NormalPoisonVial)
                    : default(BattleMeasurementSource));
        }

        /// <summary>Burn·Poison의 실제 증감만 따라간다. 늘어난 양은 이번 부여 측, 0이 되면 수명과 함께 기록을 비운다.</summary>
        private void TrackDotAttribution(StatusType type, int before, int after)
        {
            if (type != StatusType.Burn && type != StatusType.Poison) return;
            if (after <= 0)
            {
                _dotAttribution.Remove(type);
                return;
            }
            if (!_dotAttribution.TryGetValue(type, out var ledger))
                _dotAttribution[type] = ledger = new DotAttributionLedger();
            if (after > before) ledger.Gain(_pendingDotSource, after - before, ++_lastDotRecordOrder);
            else if (after < before) ledger.Lose(before - after);
        }

        /// <summary>현재 수명의 스택 부여 기록 (적용 순서, 실제 증가량).</summary>
        internal IReadOnlyList<StatusStackRecord> StackRecords(StatusType type) =>
            _dotAttribution.TryGetValue(type, out var ledger) ? ledger.Records : System.Array.Empty<StatusStackRecord>();

        /// <summary>지금 스택 전체로 피해가 나면 누구의 피해인가. 섞였으면 확인 불가다.</summary>
        internal StatusDamageAttribution DamageAttribution(StatusType type) =>
            _dotAttribution.TryGetValue(type, out var ledger) ? ledger.Attribution : StatusDamageAttribution.None;

        /// <summary>한 측의 남은 스택. 혼합 스택이 줄어 출처별 잔량을 정할 수 없으면 false.</summary>
        internal bool TryGetRemainingStacks(StatusType type, StatusSourceSide side, out int amount)
        {
            if (_dotAttribution.TryGetValue(type, out var ledger)) return ledger.TryGetRemaining(side, out amount);
            amount = 0;
            return true;
        }

        /// <summary>상세 코드 = "정의#수명번호:사유". Shield는 ":N일반/E적단계" 구획을 덧붙인다.</summary>
        private void Notify(string id, string reason, int delta, int after, bool shield)
        {
            string detail = $"{id}:{reason}" + (shield ? $":N{_normalShield}/E{_enemyPhaseShield}" : "");
            _journal?.RecordStatusChanged(_owner, detail, delta, after);
        }

        /// <summary>성배 표식은 실제 Burn보다 많아질 수 없다. 다른 출처를 다음 턴에 걷어 내지 않게 한다 (D-90).</summary>
        private void ClampCorruptChaliceBurn()
        {
            if (_owner is RuntimePlayer player && player.CorruptChaliceBurn > Stacks(StatusType.Burn))
                player.CorruptChaliceBurn = Stacks(StatusType.Burn);
        }
    }
}
