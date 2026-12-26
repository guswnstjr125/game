using System.Collections.Generic;
using System.Linq;

namespace DarkLegion.Core
{
    /// <summary>개별 공격 거부 사유 (`RD05-K01·K04`, `RD-02` §5 분류).</summary>
    public enum AttackRejection
    {
        None = 0,
        /// <summary>플레이어 행동 단계가 아니거나 전투 종료·처리 중·선택 대기.</summary>
        NotPlayerActionable,
        InvalidAttacker,
        /// <summary>소환 라운드라 기본 공격 자격이 없다 (`RD05-R10`).</summary>
        NotEligibleThisRound,
        NoAttacksRemaining,
        ActionBlocked,
        InvalidTarget,
        /// <summary>유효한 도발 적이 있는데 다른 대상을 골랐다 (`RD06-P02·P03`).</summary>
        TauntRestricted
    }

    public sealed class AttackResult
    {
        public AttackRejection Rejection { get; }
        /// <summary>실행한 판정 단위의 사건 묶음. 거부하면 null.</summary>
        public JudgmentEventBatch Events { get; }
        public bool Accepted => Rejection == AttackRejection.None;

        internal AttackResult(AttackRejection rejection, JudgmentEventBatch events)
        {
            Rejection = rejection;
            Events = events;
        }
    }

    public sealed partial class BattleContext
    {
        /// <summary>
        /// 개별 공격 입력 (`RD-05` §4, X04). 유효하면 독립 판정 단위 하나로 즉시 처리한다.
        /// 거부하면 판정 단위를 시작하지 않아 상태·난수·사건 순번·공격 횟수가 그대로다 (`RD05-K04`).
        /// </summary>
        public AttackResult TryAttack(RuntimeMonster attacker, RuntimeEnemy target)
        {
            var rejection = CheckAttack(attacker, target);
            if (rejection != AttackRejection.None) return new AttackResult(rejection, null);
            var events = ExecuteJudgment(new JudgmentInputRecord("Attack", attacker.EntityId, target.EntityId),
                c => c.ResolveAttack(attacker, target, new AttackSequence()), JudgmentInputKind.Player);
            return new AttackResult(AttackRejection.None, events);
        }

        /// <summary>도발 중인 적이 있어 다른 적을 직접 공격할 수 없는지 (`RD05-K01` 7).</summary>
        internal bool HasTauntingEnemy => Enemies.Any(IsValidTaunt);

        /// <summary>상태를 바꾸지 않고 개별 공격 가능 여부를 판정한다 (`RD05-K01`).</summary>
        public AttackRejection CheckAttack(RuntimeMonster attacker, RuntimeEnemy target)
        {
            var rejection = CheckAttacker(attacker);
            return rejection != AttackRejection.None ? rejection : CheckAttackTarget(target);
        }

        /// <summary>대상 쪽 검사 (`RD05-K01` 6·7). 개별 공격과 임시 일괄 공격이 함께 쓴다.</summary>
        private AttackRejection CheckAttackTarget(RuntimeEnemy target)
        {
            if (!IsAttackableEnemy(target)) return AttackRejection.InvalidTarget;
            if (!target.Statuses.Has(StatusType.Taunt) && Enemies.Any(IsValidTaunt)) return AttackRejection.TauntRestricted;
            return AttackRejection.None;
        }

        /// <summary>지금 고를 수 있는 공격 대상. 공격할 수 없는 몬스터면 빈 목록.</summary>
        public IReadOnlyList<RuntimeEnemy> LegalAttackTargets(RuntimeMonster attacker) =>
            Enemies.Where(e => CheckAttack(attacker, e) == AttackRejection.None).ToList();

        /// <summary>대상과 관계없이 지금 직접 공격할 수 있는 아군인지.</summary>
        internal bool CanStillAttack(RuntimeMonster attacker) => CheckAttacker(attacker) == AttackRejection.None;

        private AttackRejection CheckAttacker(RuntimeMonster attacker)
        {
            if (IsSessionClosed || IsBattleEnded || BlocksNormalInput || !IsStableBoundary || !AcceptsCommandInput)
                return AttackRejection.NotPlayerActionable;
            if (!IsValidLiveUnit(attacker, requireTargetable: false) || !Allies.Contains(attacker)
                || !Field.PositionOf(attacker).HasValue)
                return AttackRejection.InvalidAttacker;
            if (!attacker.CanBasicAttack(Turn)) return AttackRejection.NotEligibleThisRound;
            if (attacker.RemainingAttacks <= 0) return AttackRejection.NoAttacksRemaining;
            if (!attacker.Statuses.CanDirectAttack) return AttackRejection.ActionBlocked;
            return AttackRejection.None;
        }

        /// <summary>
        /// 임시 호환 일괄 공격의 대상. 지정 대상이 개별 공격과 같은 검사를 통과하면 그대로 쓴다.
        /// 아니면 도발 적 중 등장 순서(개체 ID 발급 순, `RD06-A04`·`P07`)가 가장 이른 개체,
        /// 도발이 없으면 기존 기본 대상. 공격할 대상이 없으면 null.
        /// </summary>
        internal RuntimeEnemy BatchAttackTarget(RuntimeMonster attacker)
        {
            if (CheckAttackTarget(attacker.AttackTarget) == AttackRejection.None) return attacker.AttackTarget;
            return Enemies.Where(IsValidTaunt).OrderBy(e => e.EntityId.Value.Sequence).FirstOrDefault()
                ?? TurnFlow.DefaultAllyTarget(this);
        }

        private bool IsAttackableEnemy(RuntimeEnemy enemy) =>
            IsValidLiveUnit(enemy, requireTargetable: true) && Enemies.Contains(enemy);

        private bool IsValidTaunt(RuntimeEnemy enemy) =>
            enemy.Statuses.Has(StatusType.Taunt) && IsAttackableEnemy(enemy);

        /// <summary>
        /// 공격 1회의 공통 처리. 개별 공격과 임시 호환 일괄 공격(<see cref="TurnFlow.EndPlayerTurn"/>)이 함께 쓴다.
        /// 횟수 소비 → 공격 사건 A → 피해·후속 큐 처리. 대상 선택과 승패 판정은 호출측 책임이다.
        /// </summary>
        internal bool ResolveAttack(RuntimeMonster attacker, RuntimeEnemy target, AttackSequence attackSequence)
        {
            if (!attacker.TryConsumeAttack()) return false;
            BattleEventRecord declared = null;
            if (Events.HasActiveJu)
            {
                declared = Events.RecordEvent(
                    stage: BattleEventStage.Primary,
                    kind: BattleEventKind.ActionExecuted,
                    source: BattleEventSource.DirectAttack,
                    actorEntityId: attacker.EntityId,
                    targetEntityId: target.EntityId,
                    detailCode: "Attack");
                Events.PushCause(declared.Sequence);
            }
            try
            {
                MonsterEffects.Attack(this, attacker, target, attackSequence);
                Queue.Process();
            }
            finally
            {
                if (declared != null) Events.PopCause(declared.Sequence);
            }
            return true;
        }
    }
}
