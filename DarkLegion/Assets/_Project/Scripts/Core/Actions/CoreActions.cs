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
        /// <summary>몬스터 능력 피해 (IMP-090 `SkillDamageFormula`·F14): 출처의 Weak를 적용하지 않는다.</summary>
        internal bool IgnoreAttackerWeak;
        /// <summary>명시적 사건 원천 표시 (`RD-05` §16.1). 미지정 시 플래그에서 추론한다.</summary>
        public BattleEventSource? EventSource;
        internal bool IsEnemyAttack;
        internal AttackSequence AttackSequence;
        public bool IsExecute;
        /// <summary>공식 처형 (`RD16 §8`): 일반 피해 공식 없이 대상 HP를 0으로. Shield·DEF 무관, 반격은 적용 전에 확정(직접 공격 경로 유지).</summary>
        internal bool SetHpToZero;
        public StatusType? DotType;
        /// <summary>지속 피해 틱의 출처 판정. 틱 후보를 고정할 때 함께 고정한다. 피해 계산에는 쓰지 않는다 (IMP-033B A-02).</summary>
        internal StatusDamageAttribution StatusTickAttribution;
        /// <summary>
        /// 이 피해를 낸 카드. 카드가 직접 넣은 피해에만 채운다.
        /// 지속 피해, 연쇄, 소환수 공격은 비워 두고 카드 합계에 넣지 않는다.
        /// </summary>
        public string AttributionCardId;

        public int LastDealt { get; private set; }
        /// <summary>직접 공격 묶음에서 공격자가 받은 반격(B2) 실제 HP 감소량.</summary>
        public int LastCounterDealt { get; private set; }
        internal BattleEntityId? CardTargetId { get; set; }

        public override BattleActionType Type => BattleActionType.Damage;

        /// <summary>
        /// 상태를 바꾸지 않고 이 액션의 계산 피해량(d1)을 산출한다 (`IMP-013` §5.1 피해 계산/적용 분리).
        /// </summary>
        public int CalculateDamage(BattleContext context)
        {
            return CalculateDamageCore(context, BaseDamage, false);
        }

        /// <summary>전투당 1회 피해 감소를 이미 쓴 것으로 보고 계산한다. 상태는 바꾸지 않는다.</summary>
        internal int CalculateDamageWithoutLimitedReduction(BattleContext context) =>
            CalculateDamageCore(context, BaseDamage, false, limitedReduction: false);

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

        private int CalculateDamageCore(BattleContext context, int baseDamage, bool applying, bool limitedReduction = true)
        {
            if (IsReflect) return DamageCalculator.ReflectDamage(baseDamage);
            if (IsStatusTick) return DamageCalculator.TickDamage(baseDamage);
            double damageMultiplier = Multiplier == 0 ? 1 : Multiplier;
            if (context.IsAbyssHeartEmpowered(Source) && IsAttack) damageMultiplier *= 1.5;
            baseDamage = OfficialRelicEffects.AdjustOutgoingBaseDamage(context, this, baseDamage, applying);
            int flatReduction = Target != null ? MonsterEffects.DamageReductionFor(context, Target) : 0;
            if (limitedReduction) flatReduction = OfficialRelicEffects.AdjustIncomingFlatReduction(context, this, flatReduction, applying);
            return DamageCalculator.AttackDamage(new DamageRequest
            {
                BaseDamage = baseDamage,
                Multiplier = damageMultiplier,
                IsCritical = IsCritical,
                // Weak는 유닛 공격에만 (D-01: 플레이어 카드 피해에는 적용 안 함)
                AttackerWeak = !IgnoreAttackerWeak && Source != null && !(Source is RuntimePlayer) && Source.Statuses.Has(StatusType.Weak),
                TargetDef = Target != null ? Target.EffectiveDefense : 0,
                TargetVulnerable = Target != null && Target.Statuses.Has(StatusType.Vulnerable),
                IgnoreDefense = IgnoreDefense,
                PenetrationRate = PenetrationRate,
                FlatReduction = flatReduction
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

        internal static int CalculateGroupHitDamage(BattleContext context, DamageGroupHit hit, int? baseDamageOverride = null)
        {
            int baseDamage = baseDamageOverride ?? hit.BaseDamage;
            if (hit.IsReflect) return DamageCalculator.ReflectDamage(baseDamage);
            if (hit.IsStatusTick) return DamageCalculator.TickDamage(baseDamage);
            double damageMultiplier = hit.Multiplier == 0 ? 1 : hit.Multiplier;
            if (context.IsAbyssHeartEmpowered(hit.Source) && hit.IsAttack) damageMultiplier *= 1.5;
            baseDamage = OfficialRelicEffects.AdjustOutgoingBaseDamage(context, hit, baseDamage);
            int flatReduction = hit.Target != null ? MonsterEffects.DamageReductionFor(context, hit.Target) : 0;
            flatReduction = OfficialRelicEffects.AdjustIncomingFlatReduction(context, hit, flatReduction);
            return DamageCalculator.AttackDamage(new DamageRequest
            {
                BaseDamage = baseDamage,
                Multiplier = damageMultiplier,
                IsCritical = hit.IsCritical,
                AttackerWeak = !hit.IgnoreAttackerWeak && hit.Source != null && !(hit.Source is RuntimePlayer) && hit.Source.Statuses.Has(StatusType.Weak),
                TargetDef = hit.Target != null ? hit.Target.EffectiveDefense : 0,
                TargetVulnerable = hit.Target != null && hit.Target.Statuses.Has(StatusType.Vulnerable),
                IgnoreDefense = hit.IgnoreDefense,
                PenetrationRate = hit.PenetrationRate,
                FlatReduction = flatReduction
            });
        }

        internal static int ApplyDamageToUnit(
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

        internal bool Applied { get; private set; }

        public override void Execute(BattleContext context)
        {
            Applied = false;
            LastDealt = 0;
            LastCounterDealt = 0;
            if (Target == null || Target.IsDead || !Target.IsTargetable
                || (CardTargetId.HasValue && !CardTargetId.Equals(Target.EntityId))
                || (Target.EntityId.HasValue && !context.Ids.ValidateUnitReference(Target, requireTargetable: true).IsValid))
            {
                context.RecordInvalidTarget("Damage", Target, CauseEventSequence, CardTargetId);
                return;
            }
            if (Target.Flags.Invincible)
            {
                context.RecordDiagnostic("DamageNegated:Invincible", Target, CauseEventSequence);
                return;
            }
            if (IsArea) OfficialRelicEffects.BeforeEnemyAreaDamage(context, Source, Target);

            bool isDirectAttack = IsDirectAttack && !IsStatusTick && !IsCounter && !IsReflect && !IsArea && !IsExecute;
            if (isDirectAttack && Source != null && Source.IsDead)
            {
                context.RecordDiagnostic("Cancelled:DeadAttacker", Source, CauseEventSequence);
                if (IsEnemyAttack && Source is RuntimeEnemy deadEnemy)
                    context.MeasurementObserver?.OnEnemyActionCancelled(deadEnemy.DataId, BaseDamage, "Cancelled:DeadAttacker", context.Turn);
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

                int preHpB1 = Target.CurrentHP;
                int preShieldB1 = Target.Shield;
                int b1BaseDef = Target is RuntimePlayer ? 0 : Target.Defense.FinalValue;
                int b1ExtraDef = Target is RuntimePlayer ? 0 : Target.Statuses.TimedDefenseBonus;
                int b1FlatRed = 0;
                double b1Mult = Multiplier == 0 ? 1 : Multiplier;
                bool b1Weak = !IgnoreAttackerWeak && Source != null && !(Source is RuntimePlayer) && Source.Statuses.Has(StatusType.Weak);
                bool b1Vuln = Target.Statuses.Has(StatusType.Vulnerable);
                int b1EffectiveBase = baseDamage;
                if (context.MeasurementObserver != null && !SetHpToZero && !IsReflect && !IsStatusTick)
                {
                    if (context.IsAbyssHeartEmpowered(Source) && IsAttack) b1Mult *= 1.5;
                    b1EffectiveBase = OfficialRelicEffects.AdjustOutgoingBaseDamage(context, this, baseDamage, applying: false);
                    b1FlatRed = MonsterEffects.DamageReductionFor(context, Target);
                    b1FlatRed = OfficialRelicEffects.AdjustIncomingFlatReduction(context, this, b1FlatRed, applying: false);
                }

                int d1 = SetHpToZero ? System.Math.Max(0, Target.CurrentHP) : CalculateDamageCore(context, baseDamage, true);
                int d2 = isDirectAttack ? CalculateCounterDamage(context) : 0;

                // 3. 피해 묶음 {B1, B2} 적용 — 두 피해 모두 사망 확정보다 앞선다 (`RD05-C05`·`C06`·`C07`, `T5-11`·`T5-12`)
                int damageGroupId = context.NextDamageGroupId();
                bool targetWasConfirmedBefore = Target.DeathConfirmed;
                bool sourceWasConfirmedBefore = Source != null && Source.DeathConfirmed;

                LastDealt = ApplyDamageToUnit(
                    context, Source, Target, d1,
                    IgnoreShield || SetHpToZero, IsStatusTick, DotType, IsEnemyAttack, AttributionCardId);
                Applied = true;
                OfficialRelicEffects.ConsumeAppliedDamageLimits(context);
                if (context.MeasurementObserver != null)
                {
                    context.MeasurementObserver.OnDamageApplied(new BattleDamageMeasurement(
                        turn: context.Turn,
                        sourceTeam: Source == null ? (TeamType?)null : Source.Team,
                        targetTeam: Target.Team,
                        targetIsPlayer: Target is RuntimePlayer,
                        targetIsEnemy: Target is RuntimeEnemy,
                        targetIsAllyMonster: Target is RuntimeMonster && Target.Team == TeamType.Player,
                        eventSource: ResolveEventSource(bundleCause),
                        attributionCardId: AttributionCardId,
                        baseDamage: b1EffectiveBase,
                        multiplier: b1Mult,
                        isCritical: IsCritical,
                        attackerWeak: b1Weak,
                        targetBaseDef: b1BaseDef,
                        targetExtraDef: b1ExtraDef,
                        targetVulnerable: b1Vuln,
                        ignoreDefense: IgnoreDefense,
                        penetrationRate: PenetrationRate,
                        flatReduction: b1FlatRed,
                        isStatusTick: IsStatusTick,
                        dotType: DotType,
                        isEnemyAttack: IsEnemyAttack,
                        isCounter: IsCounter,
                        isReflect: IsReflect,
                        isArea: IsArea,
                        isExecution: SetHpToZero,
                        ignoreShield: IgnoreShield || SetHpToZero,
                        preHp: preHpB1,
                        postHp: Target.CurrentHP,
                        preShield: preShieldB1,
                        postShield: Target.Shield,
                        calculatedDamage: d1,
                        sourceEntitySequence: Source?.EntityId?.Sequence,
                        targetEntitySequence: Target.EntityId?.Sequence,
                        effectSource: context.MeasuredDamageSource(Source, EventSource, AttributionCardId)));
                }
                bool targetWillDie = !targetWasConfirmedBefore && Target.CurrentHP <= 0;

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
                    int preHpB2 = Source.CurrentHP;
                    int preShieldB2 = Source.Shield;
                    int b2BaseDef = Source is RuntimePlayer ? 0 : Source.Defense.FinalValue;
                    int b2ExtraDef = Source is RuntimePlayer ? 0 : Source.Statuses.TimedDefenseBonus;
                    // B1이 대상 HP를 0으로 만들어도 이미 확정된 B2는 그대로 적용한다 (`RD05-C05`, `T5-12`).
                    LastCounterDealt = ApplyDamageToUnit(
                        context, Target, Source, d2,
                        ignoreShield: false, isStatusTick: false, dotType: null, isEnemyAttack: false, attributionCardId: null);
                    if (context.MeasurementObserver != null)
                    {
                        int counterAtk = Target is RuntimeMonster counterAlly ? context.EffectiveAttack(counterAlly) : Target.Attack.FinalValue;
                        context.MeasurementObserver.OnDamageApplied(new BattleDamageMeasurement(
                            turn: context.Turn,
                            sourceTeam: Target.Team,
                            targetTeam: Source.Team,
                            targetIsPlayer: Source is RuntimePlayer,
                            targetIsEnemy: Source is RuntimeEnemy,
                            targetIsAllyMonster: Source is RuntimeMonster && Source.Team == TeamType.Player,
                            eventSource: BattleEventSource.Counter,
                            attributionCardId: null,
                            baseDamage: counterAtk,
                            multiplier: 1.0,
                            isCritical: false,
                            attackerWeak: Target.Statuses.Has(StatusType.Weak),
                            targetBaseDef: b2BaseDef,
                            targetExtraDef: b2ExtraDef,
                            targetVulnerable: Source.Statuses.Has(StatusType.Vulnerable),
                            ignoreDefense: false,
                            penetrationRate: 0f,
                            flatReduction: MonsterEffects.DamageReductionFor(context, Source),
                            isStatusTick: false,
                            dotType: null,
                            isEnemyAttack: false,
                            isCounter: true,
                            isReflect: false,
                            isArea: false,
                            isExecution: false,
                            ignoreShield: false,
                            preHp: preHpB2,
                            postHp: Source.CurrentHP,
                            preShield: preShieldB2,
                            postShield: Source.Shield,
                            calculatedDamage: d2,
                            sourceEntitySequence: Target.EntityId?.Sequence,
                            targetEntitySequence: Source.EntityId?.Sequence,
                            effectSource: context.MeasuredDamageSource(Target, BattleEventSource.Counter, null)));
                    }
                    attackerWillDie = !sourceWasConfirmedBefore && Source.CurrentHP <= 0;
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
                //    사망 확정 전에 등록해 출처가 같은 묶음에서 사망하면 실행 시점 자격 검사로 공식 취소된다 (`RD05-C12`·`C13`·`X11`).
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
                    // IMP-082 D-03: 공식 직접 공격 후 생존 상대 특성 (TK03). 직접 공격 B1에서만, 사망 확정 대상 제외.
                    if (isDirectAttack && !targetWillDie && Source is RuntimeMonster traitOwner && traitOwner.OfficialAttackTrait != null)
                        OfficialCompositeRuntime.EnqueueAfterDirectAttackTrait(context, traitOwner, Target, b1EventSeq);
                    // IMP-090: 공식 몬스터 특성 OnAttack·AfterDirectAttackReceived (직접 공격 B1에서만).
                    if (isDirectAttack)
                        OfficialMonsterTraitRuntime.OnDirectAttack(context, Source, Target, targetWillDie, attackerWillDie, b1EventSeq);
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

                // 5. 피해 적용 순서대로 사망 확정(DeathRecord 생성 + UnitDied 기록 + Death 큐 등록): 대상(C1) → 공격자(C2) (`RD05-X05`, `T5-11`·`T5-51`)
                if (targetWillDie)
                {
                    context.ConfirmDeath(
                        Target,
                        Source,
                        b1EventSeq ?? bundleCause,
                        DeathKind.Damage,
                        damageGroupId,
                        isExecute: IsExecute,
                        // 함정은 처치자 개체가 없는 플레이어 스킬 피해다 (RD-13 U13-7).
                        statusTickAttribution: IsStatusTick && DotType.HasValue ? StatusTickAttribution
                            : EventSource == BattleEventSource.Trap ? StatusDamageAttribution.Player : StatusDamageAttribution.None);
                }

                if (attackerWillDie)
                {
                    context.ConfirmDeath(
                        Source,
                        Target,
                        b2EventSeq ?? bundleCause,
                        DeathKind.Damage,
                        damageGroupId,
                        isExecute: false);
                }

                if (Target is RuntimePlayer && LastDealt > 0 && !DotType.HasValue)
                    context.Traps.OnPlayerHpLost(Source, b1EventSeq ?? bundleCause);

                if (Target is RuntimeEnemy enemyTarget && LastDealt > 0)
                {
                    bool eligibleDirect = isDirectAttack && Source is RuntimeMonster allyAttacker && allyAttacker.Team == TeamType.Player;
                    bool eligibleTrap = EventSource == BattleEventSource.Trap && !IsStatusTick && !IsCounter && !IsReflect
                        && OfficialRelicEffects.IsApprovedDirectDamageTrap(AttributionCardId);
                    if (eligibleDirect || eligibleTrap)
                    {
                        OfficialRelicEffects.OnEnemyActualHpDamage(
                            context, enemyTarget, LastDealt,
                            System.Math.Max(0, enemyTarget.CurrentHP),
                            enemyTarget.MaxHP.FinalValue,
                            targetWillDie);
                    }
                }
            }
            finally
            {
                if (attackEventSeq.HasValue) context.Events.PopCause(attackEventSeq.Value);
            }
        }

        public override string ToString() => $"Damage {BaseDamage} → {Target?.UnitId}";
    }

    /// <summary>
    /// 사망 처리의 칸 해제 단계 (`RD-05` §9.1·§10.2·§10.4 `RD05-F08` 3).
    /// 전장 제거·슬롯 해제·충원 예약(`R`)·카드 이동을 수행하고 처치 → 사망 → 그 밖(등장 순서) 순으로 트리거를 등록한다.
    /// 동일 개체에 대한 중복 제거·중복 트리거 등록을 방지한다.
    /// </summary>
    public sealed class DeathAction : BattleAction
    {
        public RuntimeUnit Unit;
        public BattleEntityId? ExpectedEntityId;
        public bool IsSacrifice;
        public RuntimeUnit Killer;
        public DeathRecord DeathRecord { get; set; }

        public override BattleActionType Type => BattleActionType.Death;

        public override void Execute(BattleContext context)
        {
            if (Unit == null) return;
            // FIX-014-04: 이미 제거·칸 해제가 완료된 사망 기록에 대한 지연/중복 DeathAction 차단.
            if (DeathRecord != null && DeathRecord.RemovalResolved) return;
            // FIX-014-04: 부활 등으로 EntityId가 바뀐 개체에 대해 이전 생애의 지연 DeathAction이 적용되는 문제 차단.
            var expectedId = ExpectedEntityId ?? DeathRecord?.EntityId;
            if (expectedId.HasValue && (!Unit.EntityId.HasValue || !Unit.EntityId.Value.Equals(expectedId.Value)))
            {
                return;
            }
            // FIX-014-04: 살아 있는 개체에 잘못 등록된 DeathAction은 개체를 죽이거나 제거하지 않는다.
            if (!Unit.IsDead && !Unit.DeathConfirmed)
            {
                context.RecordInvalidTarget("Death", Unit, CauseEventSequence);
                return;
            }
            if (Unit.DeathResolved) return;
            Unit.DeathResolved = true;

            // DamageAction/SacrificeAction을 거치지 않고 MarkDead 후 직접 DeathAction을 Enqueue한 레거시 호출 호환: 사망 확정 1회 보장.
            if (DeathRecord == null)
            {
                DeathRecord = context.ConfirmDeath(
                    Unit,
                    Killer,
                    CauseEventSequence,
                    IsSacrifice ? DeathKind.Sacrifice : DeathKind.Damage,
                    enqueueDeathAction: false);
                if (DeathRecord == null && Unit.EntityId.HasValue)
                {
                    DeathRecord = context.FindActiveJuDeathRecord(Unit.EntityId.Value);
                }
            }
            if (DeathRecord != null)
            {
                if (DeathRecord.RemovalResolved) return;
                DeathRecord.RemovalResolved = true;
            }

            if (Unit is RuntimeMonster deadMonster)
                deadMonster.LastDeathPosition = DeathRecord?.SlotAtDeath ?? context.Field.PositionOf(deadMonster);
            if (Unit is RuntimeMonster ally && ally.Team == TeamType.Player && !IsSacrifice && ally.DataId != "NEC_ACT_002")
                context.MetaNonSacrificeAllyDeaths++;

            int? deathCause = DeathRecord?.DeathEventSequence ?? CauseEventSequence;
            bool pushedDeathCause = false;
            if (deathCause.HasValue && context.Events.ContainsEventInActiveJu(deathCause.Value))
            {
                context.Events.PushCause(deathCause.Value);
                pushedDeathCause = true;
            }

            try
            {
                // 1. 전장 제거 · 칸 해제 · 충원 예약 R 결정 (`RD05-F08` 3, `RD04-Q13`)
                bool removed = context.RemoveUnitAndReleaseSlot(Unit, out var releasedSlot, out bool wasBoss, out bool reservedForReinforcement);
                if (DeathRecord != null) DeathRecord.SlotReservedForReinforcement = reservedForReinforcement;

                int? slotEventSequence = null;
                if (context.Events.HasActiveJu && (releasedSlot.HasValue || wasBoss))
                {
                    int? slotCause = deathCause ?? context.Events.CurrentCauseSequence;
                    var slotEv = context.Events.RecordEvent(
                        stage: slotCause.HasValue ? BattleEventStage.Derived : BattleEventStage.Primary,
                        kind: BattleEventKind.SlotReleased,
                        source: IsSacrifice ? BattleEventSource.Sacrifice : BattleEventSource.System,
                        causeSequence: slotCause,
                        targetEntityId: Unit.EntityId,
                        detailCode: wasBoss
                            ? "Boss;Reserved=False"
                            : $"{Unit.Team}:{releasedSlot.Value};Reserved={reservedForReinforcement}");
                    slotEventSequence = slotEv.Sequence;
                    if (DeathRecord != null) DeathRecord.SlotReleasedEventSequence = slotEv.Sequence;
                    // RD04-R01: 충원 사건의 원인 순번으로 이 칸 해제 사건(D)을 연결한다.
                    if (reservedForReinforcement && releasedSlot.HasValue)
                    {
                        context.Field.SetReservedSlotReleaseCause(releasedSlot.Value, slotEv.Sequence);
                    }
                }

                // RD08-S13: 만석 경로의 희생 소환 예약은 칸 해제 직후, 카드 이동·사망 효과보다 먼저 한다.
                if (IsSacrifice && removed && releasedSlot.HasValue && Unit.Team == TeamType.Player)
                    context.OnSacrificeSlotReleased(Unit, releasedSlot.Value, slotEventSequence ?? deathCause);

                // 2. 카드 영역 이동 (`RD08-D07`: 사망 확정 → 칸 해제 → 카드 이동)
                if (removed && Unit is RuntimeMonster m && !m.IsToken)
                {
                    bool moved = context.Player?.Deck?.ReturnFromField(m.SourceCard) == true;
                    int? cardMoveEventSequence = null;
                    if (moved && slotEventSequence.HasValue)
                    {
                        cardMoveEventSequence = context.Events.RecordEvent(BattleEventStage.Derived, BattleEventKind.CardMoved,
                            IsSacrifice ? BattleEventSource.Sacrifice : BattleEventSource.System, slotEventSequence,
                            cardInstanceId: m.SourceCard.InstanceId, detailCode: $"OnField>{m.SourceCard.Zone}",
                            resolutionReason: IsSacrifice ? "Sacrifice" : "Death").Sequence;
                    }
                    // RD08-V03: 피해 사망·희생으로 버린 더미에 들어간 일반 몬스터 카드에 사망 표식 (소멸·임시·융합 결과 제외)
                    if (moved) context.MarkCardDeath(m, DeathRecord, IsSacrifice, cardMoveEventSequence ?? slotEventSequence ?? deathCause);
                }

                // 3. 사망 트리거 등록: 처치 → 사망 → 그 밖(등장 순서) (`RD05-X07`, `U05-8 A`, `U05-14 A`)
                var effectiveKiller = IsSacrifice ? null : Killer;
                bool killerDiedInSameBundle = false;
                if (effectiveKiller != null && effectiveKiller.IsDead && DeathRecord != null
                    && effectiveKiller.EntityId.HasValue
                    && context.TryGetActiveJuDeathRecord(effectiveKiller.EntityId.Value, out var killerDeath)
                    && killerDeath.DamageGroupId == DeathRecord.DamageGroupId)
                {
                    killerDiedInSameBundle = true;
                }

                context.Triggers.RaiseUnitDiedWithRecord(
                    context,
                    DeathRecord,
                    Unit,
                    effectiveKiller,
                    killerDiedInSameBundle,
                    c => EnqueueLegacyKillEffects(c, DeathRecord, Unit, effectiveKiller, killerDiedInSameBundle),
                    c => MonsterEffects.EnqueueLegacyDeathEffects(c, DeathRecord, Unit));
                if (!IsSacrifice && Unit is RuntimeMonster && Unit.Team == TeamType.Player) context.Traps.OnAllyDied(effectiveKiller);
            }
            finally
            {
                if (pushedDeathCause) context.Events.PopCause(deathCause.Value);
            }
        }

        private static void EnqueueLegacyKillEffects(
            BattleContext context,
            DeathRecord victimDeath,
            RuntimeUnit victim,
            RuntimeUnit killer,
            bool killerDiedInSameBundle)
        {
            if (victimDeath == null || victimDeath.Kind != DeathKind.Damage || killer == null) return;
            // 등록 자격 (`RD05-X11`, `T5-59`): 이전 묶음에서 이미 사망한 처치자는 등록하지 않는다.
            if (killer.IsDead && !killerDiedInSameBundle) return;

            // 적 Passive:OnKill (Kill 단계에서 Trigger 큐로 등록, 실행 자격 및 대상 유효성 검증 준수)
            if (killer is RuntimeEnemy enemyKiller && victim.Team == TeamType.Player)
            {
                var actions = context.EnemyKits?.Get(enemyKiller.DataId);
                if (actions != null)
                {
                    foreach (var action in actions)
                    {
                        if (action.Condition == "Passive:OnKill" && action.ActionType == "Heal")
                        {
                            int healAmount = (int)action.Value;
                            context.Queue.EnqueueTrigger(new EffectAction(BattleActionType.Heal, "EnemyPassiveOnKillHeal",
                                c => c.Heal(enemyKiller, healAmount, CardEffects.HealSrc(enemyKiller)))
                            {
                                QualificationSource = enemyKiller,
                                ExecutionQualification = c => !enemyKiller.IsDead
                                    || (killerDiedInSameBundle && enemyKiller.EntityId.HasValue
                                        && c.TryGetActiveJuDeathRecord(enemyKiller.EntityId.Value, out var kd)
                                        && kd.DamageGroupId == victimDeath.DamageGroupId)
                            });
                        }
                    }
                }
            }

            // 아군 레거시 처치 효과 (`NEC_MON_010` 부패한 기사)
            MonsterEffects.EnqueueLegacyKillEffects(context, victimDeath, victim, killer, killerDiedInSameBundle);
        }

        public override string ToString() => $"Death {Unit?.UnitId}";
    }
}
