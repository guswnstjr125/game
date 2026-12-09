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
        /// <summary>공식 1:1 직접 공격 여부 (`RD-05` §6 `RD05-C01`). 상호 피해(B1+B2) 묶음으로 처리한다.</summary>
        public bool IsDirectAttack;
        /// <summary>상호 피해 반격(B2) 여부 (`RD-05` `RD05-C02`·`C03`). 반격·공격 시·피격 시 효과를 일으키지 않는다.</summary>
        public bool IsCounter;
        /// <summary>반사 피해 여부 (`RD-05` `RD05-C04`·`C11`). 원천 표시는 Reflect이며 반격·공격 시·피격 시 효과를 일으키지 않는다.</summary>
        public bool IsReflect;
        /// <summary>광역 피해 여부 (`RD-05` §8, `RD-06` §12). 반격과 직접 피격 효과를 일으키지 않는다.</summary>
        public bool IsArea;
        /// <summary>명시적 사건 원천 표시 (`RD-05` §16.1). 미지정 시 플래그에서 추론한다.</summary>
        public BattleEventSource? EventSource;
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
        /// <summary>직접 공격 묶음에서 공격자가 받은 반격(B2) 실제 HP 감소량.</summary>
        public int LastCounterDealt { get; private set; }

        public override BattleActionType Type => BattleActionType.Damage;

        /// <summary>
        /// 상태를 바꾸지 않고 이 액션의 계산 피해량(d1)을 산출한다 (`IMP-013` §5.1 피해 계산/적용 분리).
        /// </summary>
        public int CalculateDamage(BattleContext context)
        {
            return CalculateDamageCore(context, BaseDamage);
        }

        /// <summary>
        /// 상태를 바꾸지 않고 직접 공격 시 대상이 공격자에게 줄 반격 피해량(d2)을 사전 계산한다 (`RD-05` `RD05-C05`·`D06`·`N04`).
        /// 직접 공격이 아니거나 대상이 플레이어 본체·ATK 0 이하·공격자 무효/무적이면 0을 반환한다.
        /// </summary>
        public int CalculateCounterDamage(BattleContext context)
        {
            if (!IsEligibleForMutualCounter()) return 0;
            int counterAtk = Target is RuntimeMonster counterAlly
                ? context.EffectiveAttack(counterAlly)
                : Target.Attack.FinalValue;
            return DamageCalculator.CounterDamage(new DamageRequest
            {
                BaseDamage = counterAtk,
                Multiplier = 1,
                IsCritical = false,
                AttackerWeak = Target.Statuses.Has(StatusType.Weak),
                TargetDef = Source.EffectiveDefense,
                TargetVulnerable = Source.Statuses.Has(StatusType.Vulnerable),
                IgnoreDefense = false,
                PenetrationRate = 0,
                FlatReduction = MonsterEffects.DamageReductionFor(context, Source)
            });
        }

        private bool IsEligibleForMutualCounter()
        {
            if (!IsDirectAttack || IsStatusTick || IsCounter || IsReflect || IsArea || IsExecute) return false;
            if (Source == null || Source.IsDead || Source.Flags.Invincible) return false;
            if (Target == null || Target.IsDead || Target is RuntimePlayer) return false;
            return true;
        }

        private int CalculateDamageCore(BattleContext context, int baseDamage)
        {
            if (IsReflect) return DamageCalculator.ReflectDamage(baseDamage);
            if (IsStatusTick) return DamageCalculator.TickDamage(baseDamage);
            double damageMultiplier = Multiplier == 0 ? 1 : Multiplier;
            if (context.IsAbyssHeartEmpowered(Source) && IsAttack) damageMultiplier *= 1.5;
            return DamageCalculator.AttackDamage(new DamageRequest
            {
                BaseDamage = baseDamage,
                Multiplier = damageMultiplier,
                IsCritical = IsCritical,
                // Weak는 유닛 공격에만 (D-01: 플레이어 카드 피해에는 적용 안 함)
                AttackerWeak = Source != null && !(Source is RuntimePlayer) && Source.Statuses.Has(StatusType.Weak),
                TargetDef = Target != null ? Target.EffectiveDefense : 0,
                TargetVulnerable = Target != null && Target.Statuses.Has(StatusType.Vulnerable),
                IgnoreDefense = IgnoreDefense,
                PenetrationRate = PenetrationRate,
                FlatReduction = Target != null ? MonsterEffects.DamageReductionFor(context, Target) : 0
            });
        }

        private BattleEventSource ResolveEventSource(int? cause)
        {
            if (EventSource.HasValue) return EventSource.Value;
            if (IsCounter) return BattleEventSource.Counter;
            if (IsReflect) return BattleEventSource.Reflect;
            if (IsExecute) return !string.IsNullOrEmpty(AttributionCardId) ? BattleEventSource.Skill : BattleEventSource.Trigger;
            if (IsStatusTick) return BattleEventSource.StatusTick;
            if (IsArea) return BattleEventSource.Area;
            if (IsDirectAttack) return BattleEventSource.DirectAttack;
            return cause.HasValue ? BattleEventSource.Trigger : BattleEventSource.Skill;
        }

        private static int ApplyDamageToUnit(
            BattleContext context,
            RuntimeUnit source,
            RuntimeUnit target,
            int damage,
            bool ignoreShield,
            bool isStatusTick,
            StatusType? dotType,
            bool isEnemyAttack,
            string attributionCardId)
        {
            int absorbed = damage > 0 && !ignoreShield ? target.Statuses.Absorb(damage) : 0;
            int hpLoss = damage > 0 ? damage - absorbed : 0;
            int hpBefore = target.CurrentHP;
            int hp = hpBefore - hpLoss;
            int dealt = hpBefore - hp;
            if (isStatusTick && dotType.HasValue && target is RuntimeEnemy)
            {
                if (dotType.Value == StatusType.Burn) context.MetaBurnDamage += dealt;
                if (dotType.Value == StatusType.Poison) context.MetaPoisonDamage += dealt;
            }
            target.CurrentHP = hp;
            if (hpLoss > 0 && isEnemyAttack && source is RuntimeEnemy auraBoss && auraBoss.CanExecuteWithAura(target))
                target.CurrentHP = 0;
            context.ObserveDamage(target, hpBefore, attributionCardId, source == null ? (TeamType?)null : source.Team);
            if (isStatusTick && dotType == StatusType.Burn && target is RuntimePlayer && context.Player != null)
            {
                int actual = System.Math.Max(0, hpBefore - System.Math.Max(0, target.CurrentHP));
                int relic = context.Player.CorruptChaliceBurn;
                if (relic > 0 && actual > 0)
                    context.MetaChaliceTickDamage += actual < relic ? actual : relic;
            }
            return dealt;
        }

        public override void Execute(BattleContext context)
        {
            LastDealt = 0;
            LastCounterDealt = 0;
            if (Target == null || Target.IsDead || !Target.IsTargetable)
            {
                context.RecordInvalidTarget("Damage", Target, CauseEventSequence);
                return;
            }
            if (Target.Flags.Invincible)
            {
                context.RecordDiagnostic("DamageNegated:Invincible", Target, CauseEventSequence);
                return;
            }

            bool isDirectAttack = IsDirectAttack && !IsStatusTick && !IsCounter && !IsReflect && !IsArea && !IsExecute;
            if (isDirectAttack && Source != null && Source.IsDead)
            {
                context.RecordDiagnostic("Cancelled:DeadAttacker", Source, CauseEventSequence);
                return;
            }

            // 1. 공격 사건 A 확보 (아군 ResolveAttack은 이미 A를 Push했고, 적 직접 공격은 여기서 A를 기록해 B1·B2의 공통 원인/근원으로 연결)
            int? attackEventSeq = null;
            int? bundleCause = CauseEventSequence ?? context.Events.CurrentCauseSequence;
            if (isDirectAttack && context.Events.HasActiveJu && !bundleCause.HasValue)
            {
                var declared = context.Events.RecordEvent(
                    stage: BattleEventStage.Primary,
                    kind: BattleEventKind.ActionExecuted,
                    source: BattleEventSource.DirectAttack,
                    actorEntityId: Source?.EntityId,
                    targetEntityId: Target?.EntityId,
                    detailCode: "Attack");
                context.Events.PushCause(declared.Sequence);
                attackEventSeq = declared.Sequence;
                bundleCause = declared.Sequence;
            }

            try
            {
                // 2. B1 적용 전 공격 직전 상태로 d1(직접 피해)과 d2(반격 피해)를 모두 사전 계산 (`RD05-C05`·`D07`, `T5-12`)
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

                int d1 = CalculateDamageCore(context, baseDamage);
                int d2 = isDirectAttack ? CalculateCounterDamage(context) : 0;

                // 3. 피해 묶음 {B1, B2} 적용 — 두 피해 모두 사망 확정보다 앞선다 (`RD05-C05`·`C06`·`C07`, `T5-11`·`T5-12`)
                bool targetWasDeadBefore = Target.IsDead;
                bool sourceWasDeadBefore = Source != null && Source.IsDead;

                LastDealt = ApplyDamageToUnit(
                    context, Source, Target, d1,
                    IgnoreShield, IsStatusTick, DotType, IsEnemyAttack, AttributionCardId);
                bool targetWillDie = !targetWasDeadBefore && Target.CurrentHP <= 0;

                int? b1EventSeq = null;
                if (context.Events.HasActiveJu)
                {
                    var sourceKind = ResolveEventSource(bundleCause);
                    var b1 = context.Events.RecordEvent(
                        stage: bundleCause.HasValue ? BattleEventStage.Derived : BattleEventStage.Primary,
                        kind: BattleEventKind.DamageApplied,
                        source: sourceKind,
                        causeSequence: bundleCause,
                        actorEntityId: Source?.EntityId,
                        targetEntityId: Target?.EntityId,
                        deltaValue: -LastDealt,
                        afterValue: Target.CurrentHP,
                        detailCode: AttributionCardId ?? (IsReflect ? "Reflect" : IsCounter ? "Counter" : IsStatusTick ? DotType?.ToString() : "Damage"));
                    b1EventSeq = b1.Sequence;
                }

                bool attackerWillDie = false;
                int? b2EventSeq = null;
                if (d2 > 0)
                {
                    // B1이 대상 HP를 0으로 만들어도 이미 확정된 B2는 그대로 적용한다 (`RD05-C05`, `T5-12`).
                    LastCounterDealt = ApplyDamageToUnit(
                        context, Target, Source, d2,
                        ignoreShield: false, isStatusTick: false, dotType: null, isEnemyAttack: false, attributionCardId: null);
                    attackerWillDie = !sourceWasDeadBefore && Source.CurrentHP <= 0;
                    if (context.Events.HasActiveJu)
                    {
                        var b2 = context.Events.RecordEvent(
                            stage: bundleCause.HasValue ? BattleEventStage.Derived : BattleEventStage.Primary,
                            kind: BattleEventKind.DamageApplied,
                            source: BattleEventSource.Counter,
                            causeSequence: bundleCause,
                            actorEntityId: Target?.EntityId,
                            targetEntityId: Source?.EntityId,
                            deltaValue: -LastCounterDealt,
                            afterValue: Source.CurrentHP,
                            detailCode: "Counter");
                        b2EventSeq = b2.Sequence;
                    }
                }

                // 4. B1에 반응하는 공격 시·피격 시·반사 효과를 Trigger 큐에 등록 (`RD05-F08` 1).
                //    반격(B2)·반사·광역·지속 피해에는 등록하지 않는다 (`RD05-C03`·`C09`·`C11`, `T5-52`).
                //    MarkDead 전에 등록해 출처가 같은 묶음에서 사망하면 실행 시점 자격 검사로 공식 취소된다 (`RD05-C12`·`C13`·`X11`).
                if (b1EventSeq.HasValue) context.Events.PushCause(b1EventSeq.Value);
                try
                {
                    // FIX-013-02: 직접 공격 한정 반사 등록 (`RD05-C04`·`C11`). IsAttack만으로는 우회 불가.
                    if (isDirectAttack
                        && Source != null && Source.Team == TeamType.Player
                        && Target is RuntimeEnemy counter && counter.CounterDamage > 0)
                    {
                        context.Queue.EnqueueTrigger(new DamageAction
                        {
                            Source = counter,
                            Target = Source,
                            BaseDamage = counter.CounterDamage,
                            IsReflect = true,
                            EventSource = BattleEventSource.Reflect,
                            CauseEventSequence = b1EventSeq,
                            QualificationSource = counter,
                            ExecutionQualification = _ => !counter.IsDead
                        });
                    }
                    if (IsAttack && !IsCounter && !IsReflect && Source is RuntimeMonster attacker)
                        context.Triggers.RaiseAllyAttacked(context, attacker, Target, targetWillDie);
                    // FIX-013-01: 직접 피격(EnemyAttackHit)은 공식 직접 공격(isDirectAttack)에서만 발행 (`RD05-C01`·`C09`).
                    bool isEnemyDirectHit = isDirectAttack
                        && Source is RuntimeEnemy
                        && !(Target is RuntimeEnemy);
                    if (isEnemyDirectHit)
                        context.Triggers.RaiseEnemyAttackHit(context, (RuntimeEnemy)Source, Target);
                }
                finally
                {
                    if (b1EventSeq.HasValue) context.Events.PopCause(b1EventSeq.Value);
                }

                // 5. 피해 적용 순서대로 사망 확정 및 Death 큐 등록: 대상(C1) → 공격자(C2) (`RD05-X05`, `T5-11`)
                bool targetKilled = targetWillDie && (Target.MarkDead() || Target.IsDead);
                bool attackerKilled = attackerWillDie && (Source.MarkDead() || Source.IsDead);

                if (targetKilled)
                {
                    if (Target is RuntimeEnemy boss && boss.IsBoss && context.Turn == 1 && context.State != BattleState.EnemyPhase)
                        context.MetaBossKilledOnFirstTurn = true;
                    if (IsExecute && Source != null && Source.Team == TeamType.Player && Target is RuntimeEnemy)
                        context.MetaExecuteKills++;
                    context.Queue.EnqueueDeath(new DeathAction { Unit = Target, CauseEventSequence = b1EventSeq });
                    ApplyEnemyPassiveOnKill(context, Source, Target);
                }

                if (attackerKilled)
                {
                    if (Source is RuntimeEnemy deadBoss && deadBoss.IsBoss && context.Turn == 1 && context.State != BattleState.EnemyPhase)
                        context.MetaBossKilledOnFirstTurn = true;
                    context.Queue.EnqueueDeath(new DeathAction { Unit = Source, CauseEventSequence = b2EventSeq });
                    ApplyEnemyPassiveOnKill(context, Target, Source);
                }
            }
            finally
            {
                if (attackEventSeq.HasValue) context.Events.PopCause(attackEventSeq.Value);
            }
        }

        private static void ApplyEnemyPassiveOnKill(BattleContext context, RuntimeUnit killerUnit, RuntimeUnit victim)
        {
            if (!(killerUnit is RuntimeEnemy killer) || victim.Team != TeamType.Player) return;
            var actions = context.EnemyKits?.Get(killer.DataId);
            if (actions == null) return;
            foreach (var action in actions)
                if (action.Condition == "Passive:OnKill" && action.ActionType == "Heal")
                    context.Heal(killer, (int)action.Value);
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
                if (Unit != null) Unit.DeathEventSequence = ev.Sequence;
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
