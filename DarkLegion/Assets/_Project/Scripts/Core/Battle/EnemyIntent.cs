namespace DarkLegion.Core
{
    /// <summary>행동 분류 (`RD-06` §9.1·§12). 예고에 확정되어 이후 바뀌지 않는다.</summary>
    public enum IntentCategory
    {
        DirectAttack = 0,
        SingleSpecial = 1,
        MonsterArea = 2,
        FullArea = 3,
        PlayerOnly = 4,
        StatusApply = 5,
        Buff = 6,
        Summon = 7,
        OtherSpecial = 8,
        /// <summary>예고 생성 때 전체 행동 차단 ("행동 불가" 예고, `RD06-B02`).</summary>
        Disabled = 9
    }

    public enum IntentState
    {
        Pending = 0,
        /// <summary>"행동 불가" 예고. 행동 처리 없이 끝나며 패턴 복구 대상이 아니다 (`RD06-B05`).</summary>
        Disabled = 1
    }

    /// <summary>
    /// 확정된 적 행동 예고 한 건 (`RD-06` §9.1). 만든 뒤 바뀌지 않는 값 객체다.
    /// 행동자·대상은 전장 개체 ID로만 가리키며 (`RD06-D02`), 외부에서 수정할 수 없다 (`RD06-I01`).
    /// </summary>
    public sealed class EnemyIntent
    {
        /// <summary>전투 안에서 발급 순으로 고유. 재사용 없음.</summary>
        public int IntentId { get; }
        public int Round { get; }
        /// <summary>행동 목록 위치 (등장 순서, 한 적의 여러 행동은 확정 순서, `RD06-O02`).</summary>
        public int Order { get; }
        public BattleEntityId ActorId { get; }
        public string ActionId { get; }
        public IntentCategory Category { get; }
        public IntentState State { get; }
        /// <summary>단일 대상(직접 공격·단일 특수)의 예고 대상 개체 ID. 그 밖에는 null.</summary>
        public BattleEntityId? TargetId { get; }
        public double Value { get; }

        internal EnemyIntent(int intentId, int round, int order, BattleEntityId actorId, string actionId,
            IntentCategory category, IntentState state, BattleEntityId? targetId, double value)
        {
            IntentId = intentId; Round = round; Order = order; ActorId = actorId; ActionId = actionId;
            Category = category; State = state; TargetId = targetId; Value = value;
        }
    }
}
