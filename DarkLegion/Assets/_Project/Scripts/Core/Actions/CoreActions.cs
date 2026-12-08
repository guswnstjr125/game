namespace DarkLegion.Core
{
    /// <summary>한 커맨드의 다중 타격과 광역 대상에서 첫 유효 타격을 공유한다.</summary>
    internal sealed class AttackSequence
    {
        public bool HitResolved;
    }

    /// <summary>
    /// 피해 액션 (`06` §11). D-01 계산 → Shield → HP → HP ≤ 0이면 IsDead + Death Queue.
    /// 피해 감소(수정 골렘)는 틱이 아닐 때 D-01 계산 안에서 뺀다 (D-70). 아군 커맨드 공격이면 처리 뒤 AllyAttacked를 알린다.
    /// </summary>
    public sealed class DamageAction : BattleAction
    {
        public RuntimeUnit Source;
        public RuntimeUnit Target;
        public int BaseDamage;
        public bool IsCritical;
        public bool IgnoreDefense;
        public bool IgnoreShield;
        public float PenetrationRate;
        /// <summary>Burn·Poison 틱이면 true: 스택 값 그대로, DEF·Weak·Vulnerable 무시 (D-01).</summary>
        public bool IsStatusTick;
        /// <summary>행동 배율 (적 강타 ×1.5, 독물기 ×0.5). 0이면 1.</summary>
        public double Multiplier;
        /// <summary>아군 몬스터의 커맨드 공격(D-27)이면 true. 처리 뒤 공격 시 효과(OnAttack)를 알린다 (D-70).</summary>
        public bool IsAttack;
        internal bool IsEnemyAttack;
        internal AttackSequence AttackSequence;
        public bool IsExecute;
        public StatusType? DotType;
        /// <summary>
        /// 이 피해를 낸 카드. 카드가 직접 넣은 피해에만 채운다.
        /// 지속 피해, 연쇄, 소환수 공격은 비워 두고 카드 합계에 넣지 않는다.
        /// </summary>
        public string AttributionCardId;

        public int LastDealt { get; private set; }

        public override BattleActionType Type => BattleActionType.Damage;

        public override void Execute(BattleContext context)
        {
            if (Target == null || !Target.IsTargetable || Target.Flags.Invincible) return;
            int baseDamage = BaseDamage;
            if (IsAttack && (!IsStatusTick || IsExecute)
                && Source is RuntimeMonster attackingMonster && attackingMonster.Team == TeamType.Player
                && AttackSequence?.HitResolved != true)
            {
                if (AttackSequence != null) AttackSequence.HitResolved = true;
                // 처형 공격도 사용하지만 즉사 피해는 기존 값 그대로 계산한다.
                if (!IsExecute) baseDamage += context.PendingDeathCrownDamage;
                context.PendingDeathCrownDamage = 0;
            }
            double damageMultiplier = Multiplier == 0 ? 1 : Multiplier;
            if (context.IsAbyssHeartEmpowered(Source) && IsAttack) damageMultiplier *= 1.5;
            int damage = IsStatusTick
                ? DamageCalculator.TickDamage(BaseDamage)
                : DamageCalculator.AttackDamage(new DamageRequest
                {
                    BaseDamage = baseDamage,
                    Multiplier = damageMultiplier,
                    IsCritical = IsCritical,
                    // Weak는 유닛 공격에만 (D-01: 플레이어 카드 피해에는 적용 안 함)
                    AttackerWeak = Source != null && !(Source is RuntimePlayer) && Source.Statuses.Has(StatusType.Weak),
                    TargetDef = Target.EffectiveDefense,
                    TargetVulnerable = Target.Statuses.Has(StatusType.Vulnerable),
                    IgnoreDefense = IgnoreDefense,
                    PenetrationRate = PenetrationRate,
                    FlatReduction = MonsterEffects.DamageReductionFor(context, Target)
                });
            int absorbed = damage > 0 && !IgnoreShield ? Target.Statuses.Absorb(damage) : 0;
            int hpLoss = damage > 0 ? damage - absorbed : 0;
            int hpBefore = Target.CurrentHP;
            bool wasDeadBefore = Target.IsDead;
            int hp = hpBefore - hpLoss;
            LastDealt = hpBefore - hp;
            if (IsStatusTick && DotType.HasValue && Target is RuntimeEnemy)
            {
                if (DotType.Value == StatusType.Burn) context.MetaBurnDamage += LastDealt;
                if (DotType.Value == StatusType.Poison) context.MetaPoisonDamage += LastDealt;
            }
            Target.CurrentHP = hp;
            if (hpLoss > 0 && IsEnemyAttack && Source is RuntimeEnemy auraBoss && auraBoss.CanExecuteWithAura(Target))
                Target.CurrentHP = 0;
            context.ObserveDamage(Target, hpBefore, AttributionCardId, Source == null ? (TeamType?)null : Source.Team);
            if (IsStatusTick && DotType == StatusType.Burn && Target is RuntimePlayer && context.Player != null)
            {
                int actual = System.Math.Max(0, hpBefore - System.Math.Max(0, Target.CurrentHP));
                int relic = context.Player.CorruptChaliceBurn;
                if (relic > 0 && actual > 0)
                    context.MetaChaliceTickDamage += actual < relic ? actual : relic;
            }
            bool killed = !wasDeadBefore && Target.CurrentHP <= 0 && (Target.MarkDead() || Target.IsDead);
            int? damageEventSeq = null;
            if (context.Events.HasActiveJu)
            {
                int? cause = CauseEventSequence ?? context.Events.CurrentCauseSequence;
                var sourceKind = IsStatusTick ? BattleEventSource.StatusTick
                    : IsAttack ? BattleEventSource.DirectAttack
                    : cause.HasValue ? BattleEventSource.Trigger
                    : BattleEventSource.Skill;
                var ev = context.Events.RecordEvent(
                    stage: cause.HasValue ? BattleEventStage.Derived : BattleEventStage.Primary,
                    kind: BattleEventKind.DamageApplied,
                    source: sourceKind,
                    causeSequence: cause,
                    actorEntityId: Source?.EntityId,
                    targetEntityId: Target?.EntityId,
                    deltaValue: -LastDealt,
                    afterValue: Target.CurrentHP,
                    detailCode: AttributionCardId ?? (IsStatusTick ? DotType?.ToString() : "Damage"));
                context.Events.PushCause(ev.Sequence);
                damageEventSeq = ev.Sequence;
            }
            try
            {
                if (killed)
                {
                    if (Target is RuntimeEnemy boss && boss.IsBoss && context.Turn == 1 && context.State != BattleState.EnemyPhase)
                        context.MetaBossKilledOnFirstTurn = true;
                    if (IsExecute && Source != null && Source.Team == TeamType.Player && Target is RuntimeEnemy) context.MetaExecuteKills++;
                    context.Queue.EnqueueDeath(new DeathAction { Unit = Target, CauseEventSequence = damageEventSeq });
                    if (Source is RuntimeEnemy killer && Target.Team == TeamType.Player)
                    {
                        var actions = context.EnemyKits?.Get(killer.DataId);
                        if (actions != null)
                            foreach (var action in actions)
                                if (action.Condition == "Passive:OnKill" && action.ActionType == "Heal")
                                    context.Heal(killer, (int)action.Value);
                    }
                }
                if (!IsStatusTick && Source != null && Source.Team == TeamType.Player
                    && Target is RuntimeEnemy counter && counter.CounterDamage > 0)
                    context.Queue.EnqueueTrigger(new DamageAction
                    {
                        Source = counter, Target = Source, BaseDamage = counter.CounterDamage, IsStatusTick = true,
                        CauseEventSequence = damageEventSeq
                    });
                if (IsAttack && Source is RuntimeMonster attacker) context.Triggers.RaiseAllyAttacked(context, attacker, Target, killed);
                if (!IsStatusTick && Source is RuntimeEnemy enemy && !(Target is RuntimeEnemy)) context.Triggers.RaiseEnemyAttackHit(context, enemy, Target);
            }
            finally
            {
                if (damageEventSeq.HasValue) context.Events.PopCause(damageEventSeq.Value);
            }
        }

        public override string ToString() => $"Damage {BaseDamage} → {Target?.UnitId}";
    }

    /// <summary>사망 처리 (`06` §12). 전장에서 빼고 묘지에 넣는다. 몬스터 카드는 버린 더미로.</summary>
    public sealed class DeathAction : BattleAction
    {
        public RuntimeUnit Unit;
        public bool IsSacrifice;

        public override BattleActionType Type => BattleActionType.Death;

        public override void Execute(BattleContext context)
        {
            if (Unit is RuntimeMonster deadMonster) deadMonster.LastDeathPosition = context.Field.PositionOf(deadMonster);
            if (Unit is RuntimeMonster ally && ally.Team == TeamType.Player && !IsSacrifice && ally.DataId != "NEC_ACT_002") context.MetaNonSacrificeAllyDeaths++;
            int? deathEventSeq = null;
            if (context.Events.HasActiveJu)
            {
                int? cause = CauseEventSequence ?? context.Events.CurrentCauseSequence;
                var ev = context.Events.RecordEvent(
                    stage: cause.HasValue ? BattleEventStage.Derived : BattleEventStage.Primary,
                    kind: BattleEventKind.UnitDied,
                    source: IsSacrifice ? BattleEventSource.Sacrifice : BattleEventSource.System,
                    causeSequence: cause,
                    targetEntityId: Unit?.EntityId,
                    afterValue: 0,
                    detailCode: IsSacrifice ? "SacrificeDeath" : "Death");
                context.Events.PushCause(ev.Sequence);
                deathEventSeq = ev.Sequence;
            }
            try
            {
                context.Triggers.RaiseUnitDied(context, Unit, IsSacrifice); // 칸에서 빠지기 전 (`09` §5)
            }
            finally
            {
                if (deathEventSeq.HasValue) context.Events.PopCause(deathEventSeq.Value);
            }
            context.RemoveUnit(Unit);
            if (Unit is RuntimeMonster m && context.Player != null)
            {
                context.Player.Deck.ReturnFromField(m.SourceCard);
            }
        }

        public override string ToString() => $"Death {Unit?.UnitId}";
    }
}
