using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace DarkLegion.Core
{
    /// <summary>
    /// 공식 사망 종류 (`RD-05` `RD05-X04`, `RD-08` §6.1 `RD08-D01`).
    /// 융합 재료 사용 및 일반 제거(전투 종료 정리·토큰 제거)는 사망이 아니므로 포함하지 않는다.
    /// </summary>
    public enum DeathKind
    {
        /// <summary>피해 사망 (직접 공격·반격·스킬·광역·지속·사망/반사 효과 피해). 사망 효과와 처치 효과 대상.</summary>
        Damage = 0,
        /// <summary>희생 사망 (`RD08-D01`). 처치자가 비어 있으며 처치 효과는 발동하지 않는다.</summary>
        Sacrifice = 1
    }

    /// <summary>
    /// 사망 확정 시점에 생성되는 불변 사망 기록 (`RD-05` `RD05-X02`·`X10`·`X13`).
    /// 개체 참조(<see cref="RuntimeUnit"/>)를 저장하지 않고 ID와 사망 직전 스냅샷 값만 보관한다.
    /// 수명은 해당 JU가 끝날 때까지이며, 다음 JU에서는 조회할 수 없다 (`T5-77`).
    /// </summary>
    public sealed class DeathRecord
    {
        public string DataId { get; }
        public StaticContentId StaticDefinitionId { get; }
        public BattleEntityId? EntityId { get; }
        public TeamType Team { get; }
        public int AttackAtDeath { get; }
        public int MaxHpAtDeath { get; }
        public IReadOnlyDictionary<StatusType, int> StatusesAtDeath { get; }
        public SlotPosition? SlotAtDeath { get; }
        public int SpawnRound { get; }
        public int? CauseDamageEventSequence { get; }
        public int? DeathEventSequence { get; }
        public BattleEntityId? KillerEntityId { get; }
        public DeathKind Kind { get; }
        public int DamageGroupId { get; }
        public JudgmentUnitId? JuId { get; }
        /// <summary>칸 해제 시 일반·정예 적 대기열 충원 예약(`R`) 대상이었는지 (`RD04-Q13`, `RD05-E01`).</summary>
        public bool SlotReservedForReinforcement { get; internal set; }
        /// <summary>칸 해제(`SlotReleased`) 사건 순번 (`RD-05` §9.1·§16.2).</summary>
        public int? SlotReleasedEventSequence { get; internal set; }
        /// <summary>이 사망 기록에 대한 DeathAction(전장 제거·칸 해제·트리거 등록)이 이미 완료되었는지 (`FIX-014-04`).</summary>
        internal bool RemovalResolved { get; set; }

        internal DeathRecord(
            string dataId,
            StaticContentId staticDefinitionId,
            BattleEntityId? entityId,
            TeamType team,
            int attackAtDeath,
            int maxHpAtDeath,
            IDictionary<StatusType, int> statusesAtDeath,
            SlotPosition? slotAtDeath,
            int spawnRound,
            int? causeDamageEventSequence,
            int? deathEventSequence,
            BattleEntityId? killerEntityId,
            DeathKind kind,
            int damageGroupId,
            JudgmentUnitId? juId)
        {
            DataId = dataId ?? string.Empty;
            StaticDefinitionId = staticDefinitionId;
            EntityId = entityId;
            Team = team;
            AttackAtDeath = attackAtDeath;
            MaxHpAtDeath = maxHpAtDeath;
            var copy = statusesAtDeath != null
                ? new Dictionary<StatusType, int>(statusesAtDeath)
                : new Dictionary<StatusType, int>();
            StatusesAtDeath = new ReadOnlyDictionary<StatusType, int>(copy);
            SlotAtDeath = slotAtDeath;
            SpawnRound = spawnRound;
            CauseDamageEventSequence = causeDamageEventSequence;
            DeathEventSequence = deathEventSequence;
            KillerEntityId = killerEntityId;
            Kind = kind;
            DamageGroupId = damageGroupId;
            JuId = juId;
        }

        public int StatusStacksAtDeath(StatusType type) =>
            StatusesAtDeath.TryGetValue(type, out int v) ? v : 0;
    }

    /// <summary>
    /// 동일 피해 묶음(`RD-05` `RD05-W01`) 안의 개별 피해 항목.
    /// </summary>
    public sealed class DamageGroupHit
    {
        public RuntimeUnit Source;
        public RuntimeUnit Target;
        public int BaseDamage;
        public bool IsCritical;
        public bool IgnoreDefense;
        public bool IgnoreShield;
        public float PenetrationRate;
        public bool IsStatusTick;
        public double Multiplier;
        public bool IsReflect;
        public bool IsArea;
        public bool IsAttack;
        /// <summary>몬스터 능력 광역 피해 (IMP-090 `SkillDamageFormula`): 출처의 Weak를 적용하지 않는다.</summary>
        internal bool IgnoreAttackerWeak;
        internal AttackSequence AttackSequence;
        public bool IsEnemyAttack;
        public bool IsExecute;
        public StatusType? DotType;
        public BattleEventSource? EventSource;
        public string AttributionCardId;
    }

    /// <summary>
    /// 동일 피해 묶음(`RD-05` §8~§9 `RD05-W01~W06`·`X01`·`X05`)을 한 단위로 적용하고,
    /// 묶음의 모든 피해 적용이 끝난 뒤 최초 치명 피해 순서대로 사망 확정을 일괄 처리하는 액션.
    /// 한 개체가 같은 묶음에서 두 번 이상 HP ≤ 0에 도달해도 사망 확정은 1건이며 원인은 첫 치명 피해 사건이다 (`T5-24`).
    /// 광역 묶음은 실행 시점에 대상을 고정하고 등장 순서(`EntityId.Sequence`, 플레이어 본체 마지막)로 처리한다 (`T5-25`).
    /// </summary>
    public sealed class DamageGroupAction : BattleAction
    {
        private readonly List<DamageGroupHit> _explicitHits;
        private readonly RuntimeUnit _areaSource;
        private readonly TeamType? _areaTargetTeam;
        private readonly bool _areaIncludePlayer;
        private readonly int _areaBaseDamage;
        private readonly double _areaMultiplier;
        private readonly bool _areaIgnoreDefense;
        private readonly bool _areaIgnoreShield;
        private readonly bool _areaIsStatusTick;
        private readonly bool _areaIsEnemyAttack;
        private readonly BattleEventSource? _areaEventSource;
        private readonly string _areaAttributionCardId;
        private readonly Func<BattleContext, RuntimeUnit, int> _areaPerTargetDamage;

        public override BattleActionType Type => BattleActionType.Damage;

        public DamageGroupAction(IEnumerable<DamageGroupHit> hits)
        {
            if (hits == null) throw new ArgumentNullException(nameof(hits));
            _explicitHits = new List<DamageGroupHit>(hits);
        }

        private DamageGroupAction(
            RuntimeUnit source,
            TeamType targetTeam,
            bool includePlayer,
            int baseDamage,
            double multiplier,
            bool ignoreDefense,
            bool ignoreShield,
            bool isStatusTick,
            bool isEnemyAttack,
            BattleEventSource? eventSource,
            string attributionCardId,
            Func<BattleContext, RuntimeUnit, int> perTargetDamage)
        {
            _areaSource = source;
            _areaTargetTeam = targetTeam;
            _areaIncludePlayer = includePlayer;
            _areaBaseDamage = baseDamage;
            _areaMultiplier = multiplier;
            _areaIgnoreDefense = ignoreDefense;
            _areaIgnoreShield = ignoreShield;
            _areaIsStatusTick = isStatusTick;
            _areaIsEnemyAttack = isEnemyAttack;
            _areaEventSource = eventSource;
            _areaAttributionCardId = attributionCardId;
            _areaPerTargetDamage = perTargetDamage;
        }

        /// <summary>
        /// 광역 피해 묶음 생성 (`RD05-W02`·`W03`·`W04`·`W06`, `T5-25`).
        /// 실행 시점에 대상을 고정하고 등장 순서(플레이어 본체는 마지막)로 일괄 적용한 뒤 같은 순서로 사망 확정한다.
        /// </summary>
        public static DamageGroupAction CreateArea(
            RuntimeUnit source,
            TeamType targetTeam,
            int baseDamage,
            bool includePlayer = false,
            double multiplier = 1,
            bool ignoreDefense = false,
            bool ignoreShield = false,
            bool isStatusTick = false,
            bool isEnemyAttack = false,
            BattleEventSource? eventSource = null,
            string attributionCardId = null,
            Func<BattleContext, RuntimeUnit, int> perTargetDamage = null)
        {
            return new DamageGroupAction(
                source, targetTeam, includePlayer, baseDamage, multiplier,
                ignoreDefense, ignoreShield, isStatusTick, isEnemyAttack,
                eventSource ?? BattleEventSource.Area, attributionCardId, perTargetDamage);
        }

        public override void Execute(BattleContext context)
        {
            var hits = ResolveHits(context);
            if (hits.Count == 0) return;
            for (int i = 0; i < hits.Count; i++)
            {
                if (hits[i] != null && hits[i].IsArea)
                {
                    OfficialRelicEffects.BeforeAreaDamage(context);
                    break;
                }
            }

            int groupId = context.NextDamageGroupId();
            int? bundleCause = CauseEventSequence ?? context.Events.CurrentCauseSequence;
            var lethalOrder = new List<RuntimeUnit>();
            (RuntimeUnit source, int? cause)? playerLoss = null;
            var lethalMeta = new Dictionary<RuntimeUnit, (RuntimeUnit killer, int? firstLethalSeq, bool isExecute, bool byTrap)>();
            var starterTrapHits = new List<(RuntimeEnemy enemy, int dealt)>();

            for (int i = 0; i < hits.Count; i++)
            {
                var hit = hits[i];
                if (hit == null) continue;
                var target = hit.Target;
                // 묶음 시작 전에 이미 사망 확정되었거나 대상 지정 불가인 개체는 대상 무효 (`RD05-W05`).
                // 단, 같은 묶음 안에서 앞선 피해로 HP ≤ 0이 되었지만 아직 사망 확정 전인 개체는 W04에 따라 묶음 피해를 계속 받는다 (`T5-24`).
                bool alreadyConfirmedBeforeGroup = target == null || target.DeathConfirmed
                    || (target.IsDead && !lethalMeta.ContainsKey(target))
                    || (!target.IsDead && !target.IsTargetable);
                if (alreadyConfirmedBeforeGroup)
                {
                    context.RecordInvalidTarget("Damage", target, bundleCause);
                    continue;
                }
                if (target.Flags.Invincible)
                {
                    context.RecordDiagnostic("DamageNegated:Invincible", target, bundleCause);
                    continue;
                }

                int effectiveBaseDamage = hit.BaseDamage;
                if (hit.IsAttack && (!hit.IsStatusTick || hit.IsExecute)
                    && hit.Source is RuntimeMonster attackingMonster && attackingMonster.Team == TeamType.Player
                    && hit.AttackSequence?.HitResolved != true)
                {
                    if (hit.AttackSequence != null) hit.AttackSequence.HitResolved = true;
                    if (!hit.IsExecute) effectiveBaseDamage += context.PendingDeathCrownDamage;
                    context.PendingDeathCrownDamage = 0;
                }

                int preHpGrp = target.CurrentHP;
                int preShieldGrp = target.Shield;
                int grpBaseDef = target is RuntimePlayer ? 0 : target.Defense.FinalValue;
                int grpExtraDef = target is RuntimePlayer ? 0 : target.Statuses.TimedDefenseBonus;
                int grpFlatRed = 0;
                double grpMult = hit.Multiplier == 0 ? 1 : hit.Multiplier;
                int grpBaseDmg = effectiveBaseDamage;
                if (context.MeasurementObserver != null && !hit.IsReflect && !hit.IsStatusTick)
                {
                    if (context.IsAbyssHeartEmpowered(hit.Source) && hit.IsAttack) grpMult *= 1.5;
                    grpBaseDmg = OfficialRelicEffects.AdjustOutgoingBaseDamage(context, hit, effectiveBaseDamage, applying: false);
                    grpFlatRed = MonsterEffects.DamageReductionFor(context, target);
                    grpFlatRed = OfficialRelicEffects.AdjustIncomingFlatReduction(context, hit, grpFlatRed, applying: false);
                }

                int damage = DamageAction.CalculateGroupHitDamage(context, hit, effectiveBaseDamage);
                int dealt = DamageAction.ApplyDamageToUnit(
                    context, hit.Source, target, damage,
                    hit.IgnoreShield, hit.IsStatusTick, hit.DotType, hit.IsEnemyAttack, hit.AttributionCardId);
                OfficialRelicEffects.ConsumeAppliedDamageLimits(context);
                if (context.MeasurementObserver != null)
                {
                    var obsSource = hit.EventSource
                        ?? (hit.IsReflect ? BattleEventSource.Reflect
                            : hit.IsStatusTick ? BattleEventSource.StatusTick
                            : hit.IsArea ? BattleEventSource.Area
                            : bundleCause.HasValue ? BattleEventSource.Trigger : BattleEventSource.Skill);
                    context.MeasurementObserver.OnDamageApplied(new BattleDamageMeasurement(
                        turn: context.Turn,
                        sourceTeam: hit.Source == null ? (TeamType?)null : hit.Source.Team,
                        targetTeam: target.Team,
                        targetIsPlayer: target is RuntimePlayer,
                        targetIsEnemy: target is RuntimeEnemy,
                        targetIsAllyMonster: target is RuntimeMonster && target.Team == TeamType.Player,
                        eventSource: obsSource,
                        attributionCardId: hit.AttributionCardId,
                        baseDamage: grpBaseDmg,
                        multiplier: grpMult,
                        isCritical: hit.IsCritical,
                        attackerWeak: !hit.IgnoreAttackerWeak && hit.Source != null && !(hit.Source is RuntimePlayer) && hit.Source.Statuses.Has(StatusType.Weak),
                        targetBaseDef: grpBaseDef,
                        targetExtraDef: grpExtraDef,
                        targetVulnerable: target.Statuses.Has(StatusType.Vulnerable),
                        ignoreDefense: hit.IgnoreDefense,
                        penetrationRate: hit.PenetrationRate,
                        flatReduction: grpFlatRed,
                        isStatusTick: hit.IsStatusTick,
                        dotType: hit.DotType,
                        isEnemyAttack: hit.IsEnemyAttack,
                        isCounter: false,
                        isReflect: hit.IsReflect,
                        isArea: hit.IsArea,
                        isExecution: false,
                        ignoreShield: hit.IgnoreShield,
                        preHp: preHpGrp,
                        postHp: target.CurrentHP,
                        preShield: preShieldGrp,
                        postShield: target.Shield,
                        calculatedDamage: damage,
                        sourceEntitySequence: hit.Source?.EntityId?.Sequence,
                        targetEntitySequence: target.EntityId?.Sequence,
                        effectSource: context.MeasuredDamageSource(hit.Source, hit.EventSource, hit.AttributionCardId)));
                }
                if (target is RuntimeEnemy trapEnemy && dealt > 0 && hit.EventSource == BattleEventSource.Trap
                    && !hit.IsStatusTick && !hit.IsReflect
                    && OfficialRelicEffects.IsApprovedDirectDamageTrap(hit.AttributionCardId))
                {
                    starterTrapHits.Add((trapEnemy, dealt));
                }

                int? dmgSeq = null;
                if (context.Events.HasActiveJu)
                {
                    var evSource = hit.EventSource
                        ?? (hit.IsReflect ? BattleEventSource.Reflect
                            : hit.IsStatusTick ? BattleEventSource.StatusTick
                            : hit.IsArea ? BattleEventSource.Area
                            : bundleCause.HasValue ? BattleEventSource.Trigger : BattleEventSource.Skill);
                    var ev = context.Events.RecordEvent(
                        stage: bundleCause.HasValue ? BattleEventStage.Derived : BattleEventStage.Primary,
                        kind: BattleEventKind.DamageApplied,
                        source: evSource,
                        causeSequence: bundleCause,
                        actorEntityId: hit.Source?.EntityId,
                        targetEntityId: target.EntityId,
                        deltaValue: -dealt,
                        afterValue: target.CurrentHP,
                        detailCode: hit.AttributionCardId ?? (hit.IsArea ? "AreaDamage" : hit.IsReflect ? "Reflect" : hit.IsStatusTick ? hit.DotType?.ToString() : "Damage"));
                    dmgSeq = ev.Sequence;
                }

                if (target is RuntimePlayer && dealt > 0 && !hit.DotType.HasValue) playerLoss = (hit.Source, dmgSeq ?? bundleCause);

                bool willDieThisHit = !target.DeathConfirmed && target.CurrentHP <= 0;
                // RD05-X01 / T5-24: 한 개체가 같은 묶음에서 두 번 이상 HP ≤ 0에 도달해도 최초 치명 피해 1건만 기록한다.
                if (willDieThisHit && !lethalMeta.ContainsKey(target))
                {
                    lethalMeta[target] = (hit.Source, dmgSeq ?? bundleCause, hit.IsExecute, hit.EventSource == BattleEventSource.Trap);
                    lethalOrder.Add(target);
                }

                // 기존 광역 몬스터 공격(HOL_MON_011)의 AllyAttacked 호환 유지 (`RD05-F08` 1: 사망 확정 전 등록)
                if (hit.IsAttack && !hit.IsReflect && hit.Source is RuntimeMonster attacker)
                {
                    if (dmgSeq.HasValue) context.Events.PushCause(dmgSeq.Value);
                    try
                    {
                        context.Triggers.RaiseAllyAttacked(context, attacker, target, willDieThisHit);
                    }
                    finally
                    {
                        if (dmgSeq.HasValue) context.Events.PopCause(dmgSeq.Value);
                    }
                }
            }

            // RD05-W04 / RD05-X05: 묶음의 모든 피해 적용이 끝난 뒤 피해 적용 순서대로 사망 확정 및 Death 큐 등록.
            for (int i = 0; i < lethalOrder.Count; i++)
            {
                var victim = lethalOrder[i];
                var meta = lethalMeta[victim];
                context.ConfirmDeath(
                    victim,
                    meta.killer,
                    meta.firstLethalSeq,
                    DeathKind.Damage,
                    groupId,
                    isExecute: meta.isExecute,
                    statusTickAttribution: victim is RuntimeEnemy && meta.byTrap ? StatusDamageAttribution.Player : StatusDamageAttribution.None);
            }
            if (playerLoss.HasValue) context.Traps.OnPlayerHpLost(playerLoss.Value.source, playerLoss.Value.cause);
            for (int i = 0; i < starterTrapHits.Count; i++)
            {
                var h = starterTrapHits[i];
                OfficialRelicEffects.OnEnemyActualHpDamage(
                    context, h.enemy, h.dealt,
                    Math.Max(0, h.enemy.CurrentHP),
                    h.enemy.MaxHP.FinalValue,
                    h.enemy.DeathConfirmed);
            }
        }

        private List<DamageGroupHit> ResolveHits(BattleContext context)
        {
            if (_explicitHits != null) return _explicitHits;
            var targets = new List<RuntimeUnit>();
            if (_areaTargetTeam == TeamType.Enemy)
            {
                for (int i = 0; i < context.Enemies.Count; i++)
                {
                    var e = context.Enemies[i];
                    if (e != null && !e.IsDead && !e.DeathConfirmed && e.IsTargetable) targets.Add(e);
                }
                if (context.Field.Boss != null && !context.Field.Boss.IsDead && !context.Field.Boss.DeathConfirmed
                    && context.Field.Boss.IsTargetable && !targets.Contains(context.Field.Boss))
                {
                    targets.Add(context.Field.Boss);
                }
            }
            else if (_areaTargetTeam == TeamType.Player)
            {
                for (int i = 0; i < context.Allies.Count; i++)
                {
                    var a = context.Allies[i];
                    if (a != null && !a.IsDead && !a.DeathConfirmed && a.IsTargetable) targets.Add(a);
                }
            }

            // RD05-W03: 등장 순서(BattleEntityId.Sequence 오름차순). 플레이어 본체는 항상 마지막.
            targets.Sort((a, b) =>
            {
                int seqA = a.EntityId.HasValue ? a.EntityId.Value.Sequence : int.MaxValue;
                int seqB = b.EntityId.HasValue ? b.EntityId.Value.Sequence : int.MaxValue;
                return seqA.CompareTo(seqB);
            });

            if (_areaIncludePlayer && context.Player != null && !context.Player.IsDead && !context.Player.DeathConfirmed && context.Player.IsTargetable)
            {
                targets.Add(context.Player);
            }

            var hits = new List<DamageGroupHit>(targets.Count);
            for (int i = 0; i < targets.Count; i++)
            {
                var t = targets[i];
                int dmg = _areaPerTargetDamage != null ? _areaPerTargetDamage(context, t) : _areaBaseDamage;
                hits.Add(new DamageGroupHit
                {
                    Source = _areaSource,
                    Target = t,
                    BaseDamage = dmg,
                    Multiplier = _areaMultiplier,
                    IgnoreDefense = _areaIgnoreDefense,
                    IgnoreShield = _areaIgnoreShield,
                    IsStatusTick = _areaIsStatusTick,
                    IsArea = true,
                    IsEnemyAttack = _areaIsEnemyAttack,
                    EventSource = _areaEventSource,
                    AttributionCardId = _areaAttributionCardId
                });
            }
            return hits;
        }

        public override string ToString() => _areaTargetTeam.HasValue
            ? $"AreaDamage({_areaTargetTeam.Value})"
            : $"DamageGroup({_explicitHits?.Count ?? 0})";
    }
}
