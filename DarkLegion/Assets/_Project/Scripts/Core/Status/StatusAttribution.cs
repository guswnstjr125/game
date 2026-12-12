using System.Collections.Generic;

namespace DarkLegion.Core
{
    /// <summary>상태 스택을 부여한 쪽. 피해 계산에는 쓰지 않는 귀속 메타데이터다 (`RD-10` S03, `RD-13` U13-7, IMP-033B A-02).</summary>
    internal enum StatusSourceSide
    {
        /// <summary>귀속 없음: 시스템·환경·층 디버프, 또는 출처가 확인되지 않은 부여.</summary>
        None = 0,
        Player = 1,
        Enemy = 2
    }

    /// <summary>Burn·Poison 피해의 치명 출처 판정 결과 (IMP-033B A-02 §5.3).</summary>
    internal enum StatusDamageAttribution
    {
        None = 0,
        Player = 1,
        Enemy = 2,
        /// <summary>같은 상태에 둘 이상의 측 스택이 섞여 치명 출처를 기존 계약으로 확인할 수 없다. 플레이어 처치로 추정하지 않는다.</summary>
        Unconfirmed = 3
    }

    /// <summary>부여 당시의 출처. 부여자가 죽거나 필드를 떠나도 이미 걸린 스택의 귀속은 바뀌지 않는다.</summary>
    internal readonly struct StatusSource
    {
        public static readonly StatusSource Unattributed = default(StatusSource);

        public StatusSourceSide Side { get; }
        public BattleEntityId? EntityId { get; }
        public string EffectId { get; }

        private StatusSource(StatusSourceSide side, BattleEntityId? entityId, string effectId)
        {
            Side = side;
            EntityId = entityId;
            EffectId = effectId;
        }

        /// <summary>효과를 실행한 개체의 팀으로 측을 정한다. 개체가 없으면 귀속 없음이다.</summary>
        public static StatusSource Of(RuntimeUnit unit, string effectId)
        {
            if (unit == null) return Unattributed;
            var side = unit.Team == TeamType.Player ? StatusSourceSide.Player
                : unit.Team == TeamType.Enemy ? StatusSourceSide.Enemy
                : StatusSourceSide.None;
            return side == StatusSourceSide.None ? Unattributed : new StatusSource(side, unit.EntityId, effectId);
        }
    }

    /// <summary>실제로 늘어난 스택 한 번의 기록 (상한에 막힌 양은 넣지 않는다).</summary>
    internal sealed class StatusStackRecord
    {
        internal StatusStackRecord(StatusSourceSide side, BattleEntityId? entityId, string effectId, int amount, int order)
        {
            Side = side;
            EntityId = entityId;
            EffectId = effectId;
            Amount = amount;
            Order = order;
        }

        public StatusSourceSide Side { get; }
        public BattleEntityId? EntityId { get; }
        public string EffectId { get; }
        public int Amount { get; }
        /// <summary>같은 개체 안의 적용 순서.</summary>
        public int Order { get; }
    }

    /// <summary>
    /// 한 개체의 Burn·Poison 수명 하나에 대한 출처 기록. 스택 수·감소·제거는 <see cref="StatusContainer"/>가 정하고
    /// 여기서는 따라가기만 한다. 한 측의 스택만 있을 때 감소는 그 측의 잔량에서 뺀다.
    /// 여러 측이 섞인 뒤 감소하면 어느 출처가 빠졌는지 기존 계약에 소비 순서가 없으므로 잔량을 정하지 않고
    /// 스택이 0이 될 때까지 <see cref="StatusDamageAttribution.Unconfirmed"/>로 둔다.
    /// </summary>
    internal sealed class DotAttributionLedger
    {
        private readonly List<StatusStackRecord> _records = new List<StatusStackRecord>();
        private readonly Dictionary<StatusSourceSide, int> _remaining = new Dictionary<StatusSourceSide, int>();
        private bool _indeterminate;

        public IReadOnlyList<StatusStackRecord> Records => _records.AsReadOnly();

        public void Gain(StatusSource source, int amount, int order)
        {
            if (amount <= 0) return;
            _records.Add(new StatusStackRecord(source.Side, source.EntityId, source.EffectId, amount, order));
            _remaining.TryGetValue(source.Side, out int current);
            _remaining[source.Side] = current + amount;
        }

        public void Lose(int amount)
        {
            if (amount <= 0 || _indeterminate) return;
            if (_remaining.Count == 1)
            {
                var side = First(_remaining.Keys);
                _remaining[side] = System.Math.Max(0, _remaining[side] - amount);
                return;
            }
            _indeterminate = true;
        }

        public bool TryGetRemaining(StatusSourceSide side, out int amount)
        {
            amount = 0;
            if (_indeterminate) return false;
            _remaining.TryGetValue(side, out amount);
            return true;
        }

        public StatusDamageAttribution Attribution
        {
            get
            {
                if (_indeterminate || _remaining.Count > 1) return StatusDamageAttribution.Unconfirmed;
                if (_remaining.Count == 0) return StatusDamageAttribution.None;
                switch (First(_remaining.Keys))
                {
                    case StatusSourceSide.Player: return StatusDamageAttribution.Player;
                    case StatusSourceSide.Enemy: return StatusDamageAttribution.Enemy;
                    default: return StatusDamageAttribution.None;
                }
            }
        }

        private static StatusSourceSide First(IEnumerable<StatusSourceSide> sides)
        {
            foreach (var side in sides) return side;
            return StatusSourceSide.None;
        }
    }
}
