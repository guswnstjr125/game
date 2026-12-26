using System;
using System.Linq;

namespace DarkLegion.Core
{
    /// <summary>개별 공격 1회의 예상 결과 (DC-BTL-09). 실제 피해 함수가 낸 값이고 함정 발동은 넣지 않는다.</summary>
    public sealed class AttackPreview
    {
        public AttackRejection Rejection { get; internal set; }
        /// <summary>대상이 받을 피해. 보호막이 먼저 막는다.</summary>
        public int Damage { get; internal set; }
        public int ShieldUsed { get; internal set; }
        public int CounterDamage { get; internal set; }
        public int CounterShieldUsed { get; internal set; }
        public bool TargetDies { get; internal set; }
        public bool AttackerDies { get; internal set; }
    }

    public sealed partial class BattleContext
    {
        /// <summary>공격하면 어떻게 될지 본다. 상태·난수·사건을 바꾸지 않는다.</summary>
        public AttackPreview PreviewAttack(RuntimeMonster attacker, RuntimeEnemy target)
        {
            var preview = new AttackPreview { Rejection = CheckAttack(attacker, target) };
            if (preview.Rejection != AttackRejection.None || target.Flags.Invincible) return preview;
            var action = MonsterEffects.DirectAttack(this, attacker, target, null);
            action.BaseDamage += PendingDeathCrownDamage;
            preview.Damage = action.CalculateDamage(this);
            preview.CounterDamage = action.CalculateCounterDamage(this);
            preview.ShieldUsed = action.IgnoreShield ? 0 : Math.Min(target.Shield, preview.Damage);
            preview.CounterShieldUsed = Math.Min(attacker.Shield, preview.CounterDamage);
            preview.TargetDies = target.CurrentHP <= preview.Damage - preview.ShieldUsed;
            preview.AttackerDies = attacker.CurrentHP <= preview.CounterDamage - preview.CounterShieldUsed;
            return preview;
        }
    }

    /// <summary>전체 자동 공격이 멈춘 까닭 (§6.1.1).</summary>
    public enum AutoAttackStop
    {
        /// <summary>멈추지 않았다. 다음 공격이 있다.</summary>
        None,
        NoAttacker,
        NoTarget,
        BattleEnded,
        AwaitChoice,
        StopRequested,
        EmergencyStopped,
        SessionClosed,
        /// <summary>플레이어가 행동할 수 있는 때가 아니다.</summary>
        Busy
    }

    /// <summary>다음 공격 하나 또는 멈춘 까닭.</summary>
    public readonly struct AutoAttackStep
    {
        public RuntimeMonster Attacker { get; }
        public RuntimeEnemy Target { get; }
        public AutoAttackStop Stop { get; }

        internal AutoAttackStep(RuntimeMonster attacker, RuntimeEnemy target)
        {
            Attacker = attacker;
            Target = target;
            Stop = AutoAttackStop.None;
        }

        internal AutoAttackStep(AutoAttackStop stop)
        {
            Attacker = null;
            Target = null;
            Stop = stop;
        }
    }

    /// <summary>
    /// 전체 자동 공격의 다음 공격을 고르는 조회 (DC-BTL-02). 공격은 호출자가 <see cref="BattleContext.TryAttack"/>으로 하나씩 실행한다.
    /// </summary>
    public static class AutoAttackPlanner
    {
        /// <param name="previous">직전 공격자. 아직 공격할 수 있으면 이어서 쓴다.</param>
        public static AutoAttackStep Next(BattleContext battle, RuntimeMonster previous = null)
        {
            if (battle == null) throw new ArgumentNullException(nameof(battle));
            if (battle.Queue.EmergencyStopped || battle.Outcome == BattleOutcome.EmergencyStopped) return new AutoAttackStep(AutoAttackStop.EmergencyStopped);
            if (battle.IsBattleEnded) return new AutoAttackStep(AutoAttackStop.BattleEnded);
            if (battle.IsSessionClosed) return new AutoAttackStep(AutoAttackStop.SessionClosed);
            if (battle.ActiveChoice != null || battle.State == BattleState.WaitingDiscard || battle.State == BattleState.WaitingReplace)
                return new AutoAttackStep(AutoAttackStop.AwaitChoice);
            if (battle.State != BattleState.PlayerPhase && battle.State != BattleState.CommandPhase || battle.Events.HasActiveJu)
                return new AutoAttackStep(AutoAttackStop.Busy);

            // 등장 순서 = 개체 ID 발급 순 (RD06-A04)
            var attackers = battle.Allies.Where(battle.CanStillAttack).OrderBy(a => a.EntityId.Value.Sequence).ToList();
            if (attackers.Count == 0) return new AutoAttackStep(AutoAttackStop.NoAttacker);
            if (previous != null && attackers.Remove(previous)) attackers.Insert(0, previous);
            foreach (var attacker in attackers)
            {
                var target = battle.LegalAttackTargets(attacker)
                    .OrderBy(e => ReferenceEquals(e, battle.Field.Boss))
                    .ThenBy(e => e.CurrentHP + e.Shield)
                    .ThenBy(e => e.EntityId.Value.Sequence).FirstOrDefault();
                if (target != null) return new AutoAttackStep(attacker, target);
            }
            return new AutoAttackStep(AutoAttackStop.NoTarget);
        }
    }
}
