using System;
using System.Collections.Generic;
using System.Linq;

namespace DarkLegion.Core
{
    /// <summary>함정 발동 조건 7종 (전체 재설계 상세 설계 §6.3.1). 데이터의 `triggerEvent`는 앞에 `Trap`이 붙는다.</summary>
    public enum TrapCondition
    {
        EnemyAttack,
        EnemySpecial,
        EnemySpawned,
        AllyLethal,
        AllyDied,
        PlayerHpLost,
        EnemyStatusApplied
    }

    /// <summary>함정이 설치 영역을 떠난 까닭 (`TrapRemoved` 사건의 ResolutionReason).</summary>
    public enum TrapRemovalReason
    {
        Fired,
        Expired,
        BattleEnd
    }

    /// <summary>함정 효과 한 단계의 종류. 화면이 짧은 효과 글을 고르는 데도 쓴다.</summary>
    public enum TrapStepKind
    {
        Damage,
        ApplyStatus,
        Shield,
        Draw
    }

    internal sealed class TrapStep
    {
        public TrapStepKind Kind;
        public int Amount;
        public StatusType? Status;
        /// <summary>앞 단계의 피해가 실제로 적용됐고 대상이 살아 있을 때만 실행한다 (`after: Survived`).</summary>
        public bool AfterSurvived;
    }

    /// <summary>함정 카드의 실행 정의 (IMP-093, DC-TRP-01·15). 공식 CardDef·EffectDef 행에서만 만든다.</summary>
    public sealed class TrapDefinition
    {
        public string CardId { get; private set; }
        public string EffectId { get; private set; }
        public TrapCondition Condition { get; private set; }
        /// <summary><see cref="TrapCondition.EnemyStatusApplied"/>의 조건 상태. 다른 조건은 null.</summary>
        public StatusType? ConditionStatus { get; private set; }
        /// <summary>효과 대상 (<see cref="TrapDataSchema"/>의 Scope 상수).</summary>
        public string Scope { get; private set; }
        /// <summary>발동하지 않으면 사라지는 라운드 수. null이면 기한이 없다.</summary>
        public int? ExpireRounds { get; private set; }
        internal IReadOnlyList<TrapStep> Steps { get; private set; }

        internal static TrapDefinition FromRows(DataRow card, DataRow effect, Func<string, string, DataRow> lookup)
        {
            const string t = SchemaTableNames.EffectDef;
            string id = effect.Str("id");
            string trigger = OfficialRows.RequiredString(effect, t, "triggerEvent");
            if (!trigger.StartsWith("Trap", StringComparison.Ordinal) || !Enum.TryParse(trigger.Substring(4), out TrapCondition condition))
                throw new OfficialCombatDataException(t, id, "triggerEvent", $"함정 발동 조건이 아닙니다: {trigger}");
            string kind = OfficialRows.RequiredString(effect, t, "kind");
            string statusId = OfficialRows.OptionalString(effect, "statusId");
            var steps = new List<TrapStep>();
            if (kind == "Composite")
            {
                var branch = OfficialRows.Map(OfficialRows.List(effect, "branches").Single());
                foreach (var raw in (IReadOnlyList<object>)OfficialRows.Value(branch, "steps"))
                {
                    var step = OfficialRows.Map(raw);
                    string stepStatus = OfficialRows.Text(step, "statusId");
                    steps.Add(new TrapStep
                    {
                        Kind = StepKind(id, OfficialRows.Text(step, "op")),
                        Amount = OfficialRows.PositiveInt(step, id, "amount"),
                        Status = stepStatus == null ? (StatusType?)null : OfficialRows.Status(lookup, stepStatus),
                        AfterSurvived = OfficialRows.Text(step, "after") == "Survived"
                    });
                }
            }
            else
            {
                var stepKind = StepKind(id, kind);
                steps.Add(new TrapStep
                {
                    Kind = stepKind,
                    Amount = OfficialRows.PositiveInt(effect, t, "amount"),
                    Status = stepKind == TrapStepKind.ApplyStatus ? OfficialRows.Status(lookup, statusId) : (StatusType?)null
                });
            }
            return new TrapDefinition
            {
                CardId = card.Str("id"),
                EffectId = id,
                Condition = condition,
                ConditionStatus = condition == TrapCondition.EnemyStatusApplied ? OfficialRows.Status(lookup, statusId) : (StatusType?)null,
                Scope = OfficialRows.RequiredString(effect, t, "targetScope"),
                ExpireRounds = card.TryGetRaw("trapExpireRounds", out _)
                    ? OfficialRows.PositiveInt(card, SchemaTableNames.CardDef, "trapExpireRounds") : (int?)null,
                Steps = steps.AsReadOnly()
            };
        }

        private static TrapStepKind StepKind(string id, string kind) =>
            Enum.TryParse(kind, out TrapStepKind parsed) ? parsed
                : throw new OfficialCombatDataException(SchemaTableNames.EffectDef, id, "kind", $"함정이 실행할 수 없는 효과입니다: {kind}");
    }

    /// <summary>설치 영역에서 발동을 기다리는 함정 하나 (상태 S1).</summary>
    public sealed class InstalledTrap
    {
        /// <summary>전투 안에서 1씩 느는 설치 순번. 처리 순서이자 화면 번호의 근거다.</summary>
        public int InstallSeq { get; }
        public RuntimeCard Card { get; }
        public TrapDefinition Definition { get; }
        public int InstalledRound { get; }

        internal InstalledTrap(int installSeq, RuntimeCard card, TrapDefinition definition, int round)
        {
            InstallSeq = installSeq;
            Card = card;
            Definition = definition;
            InstalledRound = round;
        }

        /// <summary>이번 라운드를 포함해 남은 라운드 수. 기한이 없으면 null.</summary>
        public int? RoundsLeft(int round) => Definition.ExpireRounds.HasValue
            ? Math.Max(0, InstalledRound + Definition.ExpireRounds.Value - round + 1) : (int?)null;
    }

    /// <summary>
    /// 플레이어의 함정 설치 영역 (DC-TRP-02). 칸이 아니라 설치 순서 목록이며, 함정은 개체가 아니어서 대상이 되지 않는다.
    /// 전투 안에서만 살고 저장하지 않는다 (DC-TRP-11).
    /// </summary>
    public sealed class TrapZone
    {
        /// <summary>설치 한도. PROVISIONAL이며 MS-08 측정 뒤 확정한다.</summary>
        public const int Limit = 3;

        private readonly BattleContext _ctx;
        private readonly List<InstalledTrap> _traps = new List<InstalledTrap>();
        private int _lastInstallSeq;

        internal TrapZone(BattleContext ctx)
        {
            _ctx = ctx;
            Installed = _traps.AsReadOnly();
        }

        /// <summary>발동을 기다리는 함정, 설치 순서.</summary>
        public IReadOnlyList<InstalledTrap> Installed { get; }
        public bool IsFull => _traps.Count >= Limit;

        /// <summary>함정 하나를 부른 사건: 원인 적과 대상.</summary>
        private readonly struct Cause
        {
            public readonly RuntimeEnemy Actor;
            public readonly BattleEntityId? ActorId;
            public readonly RuntimeUnit Target;
            public readonly BattleEntityId? TargetId;

            public Cause(RuntimeEnemy actor, RuntimeUnit target)
            {
                Actor = actor;
                ActorId = actor?.EntityId;
                Target = target;
                TargetId = target?.EntityId;
            }
        }

        // ---------- 설치와 정리 ----------

        /// <summary>사용한 함정 카드를 설치한다 (DC-TRP-03). 검증과 비용 지불은 카드 사용 흐름이 끝냈다.</summary>
        internal void Install(RuntimeCard card, TrapDefinition definition)
        {
            if (IsFull) throw new InvalidOperationException("trap zone is full");
            _ctx.Player.Deck.InstallTrap(card);
            _ctx.RecordKeywordMove(card, CardZone.Hand, "Use");
            var trap = new InstalledTrap(checked(++_lastInstallSeq), card, definition, _ctx.Turn);
            _traps.Add(trap);
            Record(BattleEventKind.TrapInstalled, trap, _ctx.Events.CurrentCauseSequence, afterValue: _traps.Count);
        }

        /// <summary>기한이 끝난 함정을 발동 없이 버린 더미로 보낸다. 종료 단계의 진화 처리 뒤에 부른다 (DC-TRP-07).</summary>
        internal void ExpireAtRoundEnd()
        {
            foreach (var trap in _traps.Where(t => t.Definition.ExpireRounds.HasValue
                && _ctx.Turn >= t.InstalledRound + t.Definition.ExpireRounds.Value).ToArray())
                Discard(trap, TrapRemovalReason.Expired);
        }

        /// <summary>전투가 끝나면 설치 영역을 비운다. 이후에는 어떤 함정도 발동하지 않는다.</summary>
        internal void Clear()
        {
            foreach (var trap in _traps.ToArray()) Discard(trap, TrapRemovalReason.BattleEnd);
        }

        private void Discard(InstalledTrap trap, TrapRemovalReason reason)
        {
            _traps.Remove(trap);
            _ctx.Player?.Deck?.DiscardTrap(trap.Card);
            Record(BattleEventKind.TrapRemoved, trap, _ctx.Events.CurrentCauseSequence, reason: reason);
        }

        // ---------- 선언형 조건: 함정 창 ----------

        /// <summary>
        /// 적 행동 선언 직후의 함정 창 (DC-TRP-05 1). 조건이 다른 함정도 한 목록에서 설치 순서로 처리하고, 하나를 처리하기 직전에 조건을 다시 본다.
        /// 행동한 적이 사망 확정되면 창을 닫는다. 칸 해제·사망 효과·충원은 기존 큐가 나중에 한다.
        /// </summary>
        internal void OpenDeclarationWindow(RuntimeEnemy enemy, EnemyActionDef action, RuntimeUnit target, IntentScope scope)
        {
            if (_traps.Count == 0) return;
            foreach (var trap in _traps.ToArray())
            {
                if (enemy.IsDead || _ctx.Queue.EmergencyStopped) return;
                RuntimeUnit affected;
                switch (trap.Definition.Condition)
                {
                    case TrapCondition.EnemyAttack:
                        if (!EnemyAi.IsDirectAttackDef(action)) continue;
                        affected = target;
                        break;
                    case TrapCondition.EnemySpecial:
                        if (EnemyAi.IsDirectAttackDef(action)) continue;
                        affected = null;
                        break;
                    case TrapCondition.AllyLethal:
                        affected = FirstLethalAlly(enemy, action, target, scope);
                        if (affected == null) continue;
                        break;
                    default:
                        continue;
                }
                var cause = new Cause(enemy, affected);
                _ctx.Queue.RunNested("trap", () => TryFire(trap, cause));
            }
        }

        /// <summary>이 행동으로 죽을 아군 가운데 등장 순서가 가장 이른 하나. 실제 피해 함수로 계산하며 상태를 바꾸지 않는다.</summary>
        private RuntimeMonster FirstLethalAlly(RuntimeEnemy enemy, EnemyActionDef action, RuntimeUnit target, IntentScope scope)
        {
            if (scope == IntentScope.PlayerOnly) return null;
            var hits = new List<IntentExpectedHit>();
            EnemyAi.Preview(_ctx, enemy, action, target?.EntityId, scope, hits, new List<BattleEntityId>(), out _);
            return hits.Select(h => (unit: AllyOf(h.TargetId), h.Damage))
                .Where(h => h.unit != null && !h.unit.Flags.Invincible
                    && (h.Damage >= h.unit.CurrentHP + h.unit.Shield || Executes(enemy, action, h.unit, h.unit.CurrentHP, h.Damage - h.unit.Shield)))
                .Select(h => h.unit)
                .OrderBy(u => u.EntityId?.Sequence ?? int.MaxValue)
                .FirstOrDefault();
        }

        private RuntimeMonster AllyOf(BattleEntityId id) =>
            _ctx.Allies.FirstOrDefault(a => a != null && !a.IsDead && id.Equals(a.EntityId));

        private static bool Executes(RuntimeEnemy enemy, EnemyActionDef action, RuntimeMonster ally, int hp, int hpLoss) =>
            action.ActionType == "Execution" && EnemyAi.MeetsExecution(hp, ally.MaxHP.FinalValue, action)
            || hpLoss > 0 && enemy.CanExecuteWithAura(ally);

        // ---------- 사후형 조건: 기존 후속 효과 다음에 등록 ----------

        internal void OnEnemySpawned(RuntimeEnemy enemy) => Register(TrapCondition.EnemySpawned, enemy, null);

        /// <summary>아군 사망. 희생은 부르지 않는다. 죽인 적이 없으면(지속 피해) null이다.</summary>
        internal void OnAllyDied(RuntimeUnit killer) => Register(TrapCondition.AllyDied, killer as RuntimeEnemy, null);

        /// <summary>적의 피해로 플레이어 HP가 실제로 줄었다. 지속 피해와 Shield가 모두 막은 피해는 부르지 않는다.</summary>
        internal void OnPlayerHpLost(RuntimeUnit source, int? causeSequence)
        {
            if (!(source is RuntimeEnemy enemy) || !_traps.Any(t => t.Definition.Condition == TrapCondition.PlayerHpLost)) return;
            // 같은 피해 묶음의 사망 처리와 사망 효과가 등록된 다음에 확인한다 (DC-TRP-14 순서 7).
            _ctx.Queue.EnqueueDeath(new EffectAction(BattleActionType.Trigger, "TrapCheck:PlayerHpLost",
                _ => Register(TrapCondition.PlayerHpLost, enemy, _ctx.Player)) { CauseEventSequence = causeSequence });
        }

        internal void OnEnemyStatusApplied(RuntimeEnemy enemy, StatusType status) =>
            Register(TrapCondition.EnemyStatusApplied, enemy, null, status);

        /// <summary>맞는 함정을 설치 순서대로 Trigger 큐에 넣는다. 깊이·예산·비상 중단은 큐의 기존 규칙을 따른다.</summary>
        private void Register(TrapCondition condition, RuntimeEnemy actor, RuntimeUnit target, StatusType? status = null)
        {
            if (_traps.Count == 0) return;
            var cause = new Cause(actor, target);
            foreach (var trap in _traps.Where(t => t.Definition.Condition == condition
                && (condition != TrapCondition.EnemyStatusApplied || t.Definition.ConditionStatus == status)).ToArray())
                _ctx.Queue.EnqueueTrigger(new EffectAction(BattleActionType.Trigger, $"Trap:{trap.Card.CardId}#{trap.InstallSeq}",
                    _ => TryFire(trap, cause)));
        }

        // ---------- 발동 ----------

        /// <summary>확인(S2)에 실패하면 함정은 설치된 채로 남고 상태는 바뀌지 않는다. 통과하면 소모를 확정하고 효과를 끝까지 처리한다.</summary>
        private void TryFire(InstalledTrap trap, Cause cause)
        {
            if (!_traps.Contains(trap) || _ctx.IsBattleEnded || !IsFirstTargetValid(trap.Definition, cause)) return;
            _traps.Remove(trap);
            var deck = _ctx.Player.Deck;
            deck.UseTrap(trap.Card);
            int? fired = Record(BattleEventKind.TrapFired, trap, _ctx.Events.CurrentCauseSequence, cause);
            if (fired.HasValue) _ctx.Events.PushCause(fired.Value);
            try
            {
                _ctx.RunWithOrigin(new StatusOrigin { Source = BattleEventSource.Trap, CardInstanceId = trap.Card.InstanceId },
                    new BattleMeasurementSource(BattleMeasurementSourceKind.TrapCard, trap.Definition.CardId),
                    () => RunSteps(trap.Definition, cause));
                OfficialRelicEffects.FlushShieldGrants(_ctx);
                OfficialRelicEffects.FlushAllyHeals(_ctx);
                if (_ctx.Queue.EmergencyStopped) return;
                deck.DiscardTrap(trap.Card);
                Record(BattleEventKind.TrapRemoved, trap, fired, reason: TrapRemovalReason.Fired);
            }
            finally
            {
                if (fired.HasValue) _ctx.Events.PopCause(fired.Value);
            }
        }

        private bool IsFirstTargetValid(TrapDefinition def, Cause cause)
        {
            switch (def.Scope)
            {
                case TrapDataSchema.ScopeActor: return IsLiveEnemy(cause);
                case TrapDataSchema.ScopeTarget: return IsLiveAlly(cause);
                case TrapDataSchema.ScopeAllEnemies: return OfficialCardRuntime.LockedEnemyMonsters(_ctx).Count > 0;
                case TrapDataSchema.ScopePlayer: return _ctx.Player != null && !_ctx.Player.IsDead && _ctx.Player.CurrentHP > 0;
                default: return false;
            }
        }

        private bool IsLiveEnemy(Cause cause) =>
            cause.Actor != null && Equals(cause.ActorId, cause.Actor.EntityId) && _ctx.Enemies.Contains(cause.Actor)
            && _ctx.IsValidLiveUnit(cause.Actor, requireTargetable: true);

        private bool IsLiveAlly(Cause cause) =>
            cause.Target is RuntimeMonster ally && Equals(cause.TargetId, ally.EntityId)
            && OfficialCardRuntime.IsLivingFieldAlly(_ctx, ally);

        /// <summary>단계를 순서대로 실행한다. 무효가 된 대상은 그 단계만 건너뛰고 다른 대상으로 바꾸지 않는다 (DC-TRP-09).</summary>
        private void RunSteps(TrapDefinition def, Cause cause)
        {
            bool damaged = false;
            foreach (var step in def.Steps)
            {
                if (_ctx.Queue.EmergencyStopped) return;
                if (step.AfterSurvived && !(damaged && IsLiveEnemy(cause))) return;
                switch (step.Kind)
                {
                    case TrapStepKind.Draw:
                        _ctx.Player.Deck.Draw(step.Amount);
                        break;
                    case TrapStepKind.Shield:
                        if (IsLiveAlly(cause)) cause.Target.Statuses.Apply(StatusType.Shield, step.Amount, _ctx);
                        else _ctx.RecordInvalidTarget(def.EffectId, cause.Target, expectedTargetId: cause.TargetId);
                        break;
                    case TrapStepKind.ApplyStatus:
                        foreach (var enemy in EnemyTargets(def, cause))
                            enemy.Statuses.Apply(step.Status.Value, step.Amount, _ctx, StatusSource.Of(_ctx.Player, def.CardId));
                        break;
                    default:
                        damaged = Damage(def, cause, step.Amount);
                        break;
                }
            }
        }

        /// <summary>피해 단계 하나가 피해 묶음 하나다. 함정에는 처치자가 없으므로 출처 개체를 비운다.</summary>
        private bool Damage(TrapDefinition def, Cause cause, int amount)
        {
            var targets = EnemyTargets(def, cause);
            if (targets.Count == 0) return false;
            if (def.Scope == TrapDataSchema.ScopeActor)
            {
                var hit = new DamageAction { Target = targets[0], BaseDamage = amount, EventSource = BattleEventSource.Trap, AttributionCardId = def.CardId };
                hit.Execute(_ctx);
                return hit.Applied;
            }
            new DamageGroupAction(targets.Select(e => new DamageGroupHit
            {
                Target = e, BaseDamage = amount, IsArea = true, EventSource = BattleEventSource.Trap, AttributionCardId = def.CardId
            })).Execute(_ctx);
            return true;
        }

        private List<RuntimeEnemy> EnemyTargets(TrapDefinition def, Cause cause)
        {
            if (def.Scope == TrapDataSchema.ScopeAllEnemies) return OfficialCardRuntime.LockedEnemyMonsters(_ctx);
            if (IsLiveEnemy(cause)) return new List<RuntimeEnemy> { cause.Actor };
            _ctx.RecordInvalidTarget(def.EffectId, cause.Actor, expectedTargetId: cause.ActorId);
            return new List<RuntimeEnemy>();
        }

        private int? Record(BattleEventKind kind, InstalledTrap trap, int? causeSequence, Cause cause = default,
            int? afterValue = null, TrapRemovalReason? reason = null)
        {
            if (!_ctx.Events.HasActiveJu || _ctx.IsReadOnlyCallback) return null;
            string detail = kind == BattleEventKind.TrapFired ? trap.Card.CardId + ":" + trap.Definition.Condition : trap.Card.CardId;
            return _ctx.Events.RecordEvent(causeSequence.HasValue ? BattleEventStage.Derived : BattleEventStage.Primary,
                kind, BattleEventSource.Trap, causeSequence, actorEntityId: cause.ActorId, targetEntityId: cause.TargetId,
                cardInstanceId: trap.Card.InstanceId, deltaValue: trap.InstallSeq, afterValue: afterValue,
                detailCode: detail, resolutionReason: reason?.ToString()).Sequence;
        }

        // ---------- 조회: 예고마다 발동할 함정 (DC-TRP-10) ----------

        /// <summary>
        /// 이 적의 남은 예고를 지금 상태에서 차례로 실행하면 발동할 함정, 발동 순서. 상태·난수·사건을 바꾸지 않는다.
        /// 앞 함정의 피해·Shield와 앞 공격의 피해까지 셈한다. 상태가 피해량에 주는 변화, 반격, 충원은 셈하지 않는다.
        /// </summary>
        public IReadOnlyList<InstalledTrap> PreviewTriggers(BattleEntityId enemyId)
        {
            var result = new List<InstalledTrap>();
            var enemy = _ctx.Enemies.FirstOrDefault(e => e != null && !e.IsDead && enemyId.Equals(e.EntityId));
            if (_traps.Count == 0 || enemy == null) return result;
            var vitals = new Dictionary<RuntimeUnit, (int hp, int shield)>();
            (int hp, int shield) Of(RuntimeUnit u) => vitals.TryGetValue(u, out var v) ? v : (u.CurrentHP, u.Shield);
            int Hurt(RuntimeUnit u, int damage)
            {
                var (hp, shield) = Of(u);
                int lost = Math.Max(0, damage - shield);
                vitals[u] = (hp - lost, Math.Max(0, shield - damage));
                return lost;
            }
            var granted = new HashSet<StatusType>();
            void Fire(InstalledTrap trap, RuntimeUnit target)
            {
                result.Add(trap);
                foreach (var step in trap.Definition.Steps)
                {
                    if (step.Kind == TrapStepKind.Shield && target != null) vitals[target] = (Of(target).hp, Of(target).shield + step.Amount);
                    if (step.Kind == TrapStepKind.ApplyStatus && Of(enemy).hp > 0) granted.Add(step.Status.Value);
                    if (step.Kind == TrapStepKind.Damage && (trap.Definition.Scope == TrapDataSchema.ScopeActor || !enemy.IsBoss))
                        Hurt(enemy, new DamageAction { Target = enemy, BaseDamage = step.Amount, IsArea = trap.Definition.Scope != TrapDataSchema.ScopeActor }.CalculateDamage(_ctx));
                }
            }
            bool TargetOk(TrapDefinition def, RuntimeUnit target) =>
                def.Scope == TrapDataSchema.ScopeActor ? Of(enemy).hp > 0
                : def.Scope == TrapDataSchema.ScopeTarget ? target is RuntimeMonster
                : def.Scope != TrapDataSchema.ScopeAllEnemies || OfficialCardRuntime.LockedEnemyMonsters(_ctx).Count > 0;
            void After(TrapCondition condition, Func<TrapDefinition, bool> also = null)
            {
                foreach (var trap in _traps.Where(t => !result.Contains(t) && t.Definition.Condition == condition).ToArray())
                    if ((also == null || also(trap.Definition)) && TargetOk(trap.Definition, null)) Fire(trap, null);
            }

            foreach (var entry in _ctx.IntentEntries.Where(e => e.Enemy == enemy && e.Status == IntentExecutionStatus.Pending))
            {
                bool direct = EnemyAi.IsDirectAttackDef(entry.Def);
                if (!enemy.Statuses.CanUseAbility || direct && !enemy.Statuses.CanDirectAttack) continue;
                RuntimeUnit target = null;
                if (EnemyAi.HasSingleTarget(entry.Def))
                {
                    var candidates = EnemyAi.Candidates(_ctx, enemy, entry.Def).Where(u => Of(u).hp > 0).ToList();
                    if (candidates.Count == 0) continue;
                    target = candidates.FirstOrDefault(u => entry.Intent.TargetId.Equals(u.EntityId));
                }
                var expected = new List<IntentExpectedHit>();
                EnemyAi.Preview(_ctx, enemy, entry.Def, target?.EntityId, entry.Intent.Scope, expected, new List<BattleEntityId>(), out int summons);
                var hits = expected.Select(h => (unit: (RuntimeUnit)AllyOf(h.TargetId) ?? (h.TargetId.Equals(_ctx.Player?.EntityId) ? _ctx.Player : null), h.Damage))
                    .Where(h => h.unit != null && Of(h.unit).hp > 0).OrderBy(h => h.unit is RuntimePlayer ? int.MaxValue : h.unit.EntityId.Value.Sequence).ToList();
                bool Dies(RuntimeUnit unit, int damage) => unit is RuntimeMonster ally && !unit.Flags.Invincible
                    && (damage >= Of(unit).hp + Of(unit).shield || Executes(enemy, entry.Def, ally, Of(unit).hp, damage - Of(unit).shield));
                foreach (var trap in _traps.Where(t => !result.Contains(t)).ToArray())
                {
                    if (Of(enemy).hp <= 0) return result;
                    var affected = target;
                    switch (trap.Definition.Condition)
                    {
                        case TrapCondition.EnemyAttack when direct:
                        case TrapCondition.EnemySpecial when !direct:
                            break;
                        case TrapCondition.AllyLethal:
                            affected = hits.Where(h => Dies(h.unit, h.Damage)).Select(h => h.unit).FirstOrDefault();
                            if (affected == null) continue;
                            break;
                        default:
                            continue;
                    }
                    if (TargetOk(trap.Definition, affected)) Fire(trap, affected);
                }
                if (Of(enemy).hp <= 0) return result;
                bool playerHurt = false, allyDied = false;
                foreach (var hit in hits)
                {
                    bool dies = Dies(hit.unit, hit.Damage);
                    int lost = Hurt(hit.unit, hit.Damage);
                    if (dies) vitals[hit.unit] = (0, 0);
                    allyDied |= dies;
                    playerHurt |= hit.unit is RuntimePlayer && lost > 0;
                }
                if (summons > 0) After(TrapCondition.EnemySpawned);
                if (allyDied) After(TrapCondition.AllyDied);
                if (playerHurt) After(TrapCondition.PlayerHpLost);
                After(TrapCondition.EnemyStatusApplied, d => granted.Contains(d.ConditionStatus.Value));
                if (Of(enemy).hp <= 0) return result;
            }
            return result;
        }
    }
}
