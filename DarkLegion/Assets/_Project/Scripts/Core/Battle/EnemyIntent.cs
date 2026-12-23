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

    /// <summary>예고의 대상 범위 (`RD06-§9.1·§12`). 광역은 개체 목록이 아니라 범위 유형만 확정한다 (실행 시 고정, RD05-W02).</summary>
    public enum IntentScope
    {
        SingleTarget = 0,
        MonsterArea = 1,
        FullArea = 2,
        PlayerOnly = 3,
        /// <summary>자기 측 효과(버프·소환·기타).</summary>
        Self = 4,
        /// <summary>"행동 불가" 예고.</summary>
        None = 5
    }

    /// <summary>예상 피해 한 건: 대상과 계산 피해(방어·Weak·Vulnerable·피해 감소 반영, Shield 흡수 전).</summary>
    public readonly struct IntentExpectedHit
    {
        public BattleEntityId TargetId { get; }
        public int Damage { get; }

        /// <summary>이 피해가 전투당 1회 피해 감소를 쓴다 (`RD-17` B01).</summary>
        internal bool SpendsLimitedReduction { get; }
        /// <summary>앞선 피해가 그 1회를 이미 썼을 때의 피해량.</summary>
        internal int DamageOnceSpent { get; }

        internal IntentExpectedHit(BattleEntityId targetId, int damage)
        {
            TargetId = targetId;
            Damage = DamageOnceSpent = damage;
            SpendsLimitedReduction = false;
        }

        internal IntentExpectedHit(BattleEntityId targetId, DamageAction hit, BattleContext battle)
        {
            TargetId = targetId;
            Damage = hit.CalculateDamage(battle);
            SpendsLimitedReduction = OfficialRelicEffects.SpendsLimitedReduction(battle, hit);
            DamageOnceSpent = SpendsLimitedReduction ? hit.CalculateDamageWithoutLimitedReduction(battle) : Damage;
        }
    }

    /// <summary>현재 상태 기준 조회 값 (`RD06-§9.2` 2번). 저장하지 않으며 조회는 상태·난수를 바꾸지 않는다.</summary>
    public readonly struct IntentPreview
    {
        /// <summary>예고 대상이 지금도 후보(§6 필터 1~4)에 있는가. 단일 대상이 없는 예고는 false.</summary>
        public bool TargetStillValid { get; }
        /// <summary>지금 상태로는 실행 직전 행동 차단에 걸리는가 (Stun 전체, Bind 직접 공격).</summary>
        public bool WillBeBlocked { get; }

        /// <summary>지금 상태로 실행하면 입힐 예상 피해 (단일은 예고 대상, 광역은 범위 안 대상 전체). 피해 없는 행동은 빈 목록.</summary>
        public System.Collections.Generic.IReadOnlyList<IntentExpectedHit> ExpectedHits { get; }
        /// <summary>광역·전체 효과의 지금 예상 대상 (피해가 없는 광역 상태 부여 포함). 단일·자기 측 행동은 빈 목록.</summary>
        public System.Collections.Generic.IReadOnlyList<BattleEntityId> AreaTargets { get; }
        /// <summary>소환 행동의 지금 예상 성공 수 `min(N, K, 예산)` (`RD04-M01·Q12`). 소환이 아니면 0.</summary>
        public int ExpectedSummons { get; }

        internal IntentPreview(bool targetStillValid, bool willBeBlocked,
            System.Collections.Generic.IList<IntentExpectedHit> hits, System.Collections.Generic.IList<BattleEntityId> area, int summons)
        {
            TargetStillValid = targetStillValid; WillBeBlocked = willBeBlocked;
            ExpectedHits = new System.Collections.ObjectModel.ReadOnlyCollection<IntentExpectedHit>(hits ?? new IntentExpectedHit[0]);
            AreaTargets = new System.Collections.ObjectModel.ReadOnlyCollection<BattleEntityId>(area ?? new BattleEntityId[0]);
            ExpectedSummons = summons;
        }
    }

    /// <summary>예고의 실행 결과 상태 (`RD06-§9`·§13). 확정 정보(<see cref="EnemyIntent"/>)는 바꾸지 않고 별도로 관리한다.</summary>
    public enum IntentExecutionStatus
    {
        Pending,
        Executed,
        ExecutedAfterRetarget,
        Blocked,
        NoTarget,
        ActorDied,
        Disabled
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
        /// <summary>데이터 값: 행동 배율·고정 피해·방어·회복 등 행동이 정한 수치.</summary>
        public double Value { get; }
        public float PenetrationRate { get; }
        public IntentScope Scope { get; }
        /// <summary>부여 상태 종류와 스택(기간). 상태 부여가 없으면 null·0.</summary>
        public StatusType? StatusKind { get; }
        public int StatusStacks { get; }
        public StatusType? SecondaryStatusKind { get; }
        public int SecondaryStatusStacks { get; }
        /// <summary>소환 요청 수 N (소환 행동만, 아니면 0). 실제 성공 수는 실행 결과다.</summary>
        public int SummonCount { get; }
        /// <summary>한 번의 행동 정의가 반복되는 총 횟수와 이 예고의 순번 (1부터).</summary>
        public int RepeatCount { get; }
        public int RepeatIndex { get; }

        internal EnemyIntent(int intentId, int round, int order, BattleEntityId actorId, string actionId,
            IntentCategory category, IntentState state, BattleEntityId? targetId, double value, float penetrationRate,
            IntentScope scope, StatusType? statusKind, int statusStacks, StatusType? secondaryStatusKind, int secondaryStatusStacks,
            int summonCount, int repeatCount, int repeatIndex)
        {
            IntentId = intentId; Round = round; Order = order; ActorId = actorId; ActionId = actionId;
            Category = category; State = state; TargetId = targetId; Value = value; PenetrationRate = penetrationRate;
            Scope = scope; StatusKind = statusKind; StatusStacks = statusStacks;
            SecondaryStatusKind = secondaryStatusKind; SecondaryStatusStacks = secondaryStatusStacks;
            SummonCount = summonCount; RepeatCount = repeatCount; RepeatIndex = repeatIndex;
        }
    }
}
