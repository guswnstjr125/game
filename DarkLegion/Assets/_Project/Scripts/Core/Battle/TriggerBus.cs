using System.Collections.Generic;

namespace DarkLegion.Core
{
    /// <summary>
    /// 전투 이벤트 알림 (`07`, `06` §10의 최소 구현). 구독자는 상태를 바로 바꾸지 않고 액션을 Trigger 큐에 넣는다.
    /// 지금은 카드·몬스터 효과에 필요한 사망·소환·아군 공격만 있다. 유물 등은 해당 이슈에서 늘린다.
    /// </summary>
    public sealed class TriggerBus
    {
        private readonly List<TriggerSubscription> _subscriptions = new List<TriggerSubscription>();
        private int _nextOrdinal = 1;

        /// <summary>
        /// 결정적 구독 등록 (`RD-05` `RD05-X07`·`X08`, `RD-01` `RD01-J11`). 발동 순서는 C# 이벤트 구독 순서가 아니라
        /// <see cref="Dispatch"/>가 정한다. 핸들러는 상태를 바꾸지 않고 큐에 넣을 액션만 돌려준다 (null이면 없음).
        /// 공식 문서에 구독 중복 제거 규칙이 없으므로 구독 객체 동일성만 계약이다 (같은 핸들러 2회 등록 = 구독 2개).
        /// </summary>
        public TriggerSubscription Register(TriggerEventKind kind, TriggerEffectClass effectClass, RuntimeUnit source,
            System.Func<BattleContext, TriggerEventInfo, BattleAction> handler)
        {
            if (handler == null) throw new System.ArgumentNullException(nameof(handler));
            if (source != null) ValidateSourceOwnership(source);
            var sub = new TriggerSubscription(this, kind, effectClass, source, handler, _nextOrdinal++);
            _subscriptions.Add(sub);
            return sub;
        }

        internal System.Func<BattleIdRegistry> _idRegistry;

        /// <summary>
        /// 출처 개체가 이 전투의 IMP-007 개체 레지스트리에 발급·등록된 바로 그 인스턴스인지 확인한다.
        /// 기본 생성 전투는 세션 ID가 같을 수 있어 ID 비교만으로는 부족하므로 레지스트리 기록의 유닛 참조까지 대조한다.
        /// 사망·제거(Retired)된 개체도 사망 효과 출처가 되므로 허용한다.
        /// </summary>
        private void ValidateSourceOwnership(RuntimeUnit source)
        {
            var registry = _idRegistry?.Invoke();
            if (registry == null) return;
            if (!source.EntityId.HasValue)
                throw new System.InvalidOperationException($"source {source.UnitId} has no battle entity id");
            if (!registry.TryGetEntity(source.EntityId.Value, out var record) || !ReferenceEquals(record.Unit, source))
                throw new System.InvalidOperationException($"source {source.UnitId} is not registered in this battle");
        }

        /// <summary>구독 해제. 이미 해제됐으면 false. 해제된 구독은 다시 발동하지 않는다 (재등록은 새 구독).</summary>
        public bool Unregister(TriggerSubscription subscription)
        {
            if (subscription == null || !ReferenceEquals(subscription.Owner, this) || !subscription.IsActive) return false; // 다른 버스의 구독은 건드리지 않는다
            subscription.Deactivate();
            _subscriptions.Remove(subscription);
            return true;
        }

        public int ActiveSubscriptionCount => _subscriptions.Count;

        /// <summary>
        /// 원천 몫 해제 (`RD-10` §2 "고유 지속 능력·오라", S03; `RD-09` §7·R3-D). 이 원천 개체의 구독만 해제하고 다른 원천의 구독은 그대로 둔다.
        /// <paramref name="livingOnly"/>면 사망·처치 효과 구독은 남긴다(사망 경로의 이미 정해진 사망·처치 효과는 RD-05가 처리).
        /// <paramref name="definitionId"/>를 주면 그 능력/단계 키(등록 시점 원천 정의)로 등록된 구독만 해제한다 (진화 전이).
        /// 해제는 결정적 등록 순서를 바꾸지 않으며 난수·사건을 만들지 않는다. 해제한 개수를 돌려준다.
        /// </summary>
        internal int ReleaseSource(RuntimeUnit source, bool livingOnly, string definitionId = null)
        {
            if (source == null) return 0;
            int released = 0;
            for (int i = _subscriptions.Count - 1; i >= 0; i--)
            {
                var sub = _subscriptions[i];
                if (!ReferenceEquals(sub.Source, source)) continue;
                if (livingOnly && (sub.EffectClass == TriggerEffectClass.Death || sub.EffectClass == TriggerEffectClass.Kill)) continue;
                if (definitionId != null && sub.SourceDefinitionId != definitionId) continue;
                sub.Deactivate();
                _subscriptions.RemoveAt(i);
                released++;
            }
            return released;
        }

        /// <summary>전투 세션 종료 시 모든 트리거 구독과 레거시 이벤트 핸들러를 해제한다 (`IMP-009`, `RD-02` §8).</summary>
        internal void ClearAllSubscriptions()
        {
            for (int i = 0; i < _subscriptions.Count; i++)
            {
                _subscriptions[i].Deactivate();
            }
            _subscriptions.Clear();
            UnitDied = null;
            AllySummoned = null;
            AllyAttacked = null;
            EnemyAttackHit = null;
        }

        /// <summary>
        /// 사건 하나에 반응하는 구독을 결정적 순서로 Trigger 큐에 등록한다 (`RD05-F08` 3, `RD05-X07`):
        /// 처치 → 사망 → 그 밖의 효과(출처 개체의 등장 순서 = <see cref="BattleEntityId"/> 발급 순).
        /// 개체가 아닌 출처는 개체 뒤에 등록 순번으로만 고정한다 (정식 순서는 RD-17). 칸 번호·컬렉션 열거·문자열 ID는 쓰지 않는다.
        /// 등록 자격이 없는 효과는 등록하지 않는다 (`RD05-X11`). 큐에 넣은 개수를 돌려준다.
        /// </summary>
        public int Dispatch(BattleContext ctx, TriggerEventInfo info)
        {
            return DispatchCore(ctx, info, filterClass: null);
        }

        private int DispatchCore(BattleContext ctx, TriggerEventInfo info, TriggerEffectClass? filterClass)
        {
            if (ctx == null) throw new System.ArgumentNullException(nameof(ctx));
            if (info == null) throw new System.ArgumentNullException(nameof(info));
            // 이 버스가 속한 전투의 컨텍스트만 허용한다 (IMP-007 세션 수명). 핸들러 호출·큐 등록 전에 거부한다.
            if (!ReferenceEquals(ctx.Triggers, this))
                throw new System.InvalidOperationException("dispatch context does not own this TriggerBus");
            var matches = new List<TriggerSubscription>();
            foreach (var sub in _subscriptions)
            {
                if (filterClass.HasValue && sub.EffectClass != filterClass.Value) continue;
                if (sub.Kind == info.Kind && IsRegistrationQualified(ctx, sub, info)) matches.Add(sub);
            }
            matches.Sort(CompareOrder);
            int registered = 0;
            foreach (var sub in matches)
            {
                if (!sub.IsActive) continue; // 앞선 효과가 해제한 구독은 발동하지 않는다
                var action = sub.Handler(ctx, info);
                if (action == null) continue;
                action.TriggerDepth = ctx.Queue.CurrentTriggerDepth + 1;
                var captured = sub;
                var capturedInfo = info;
                var existing = action.ExecutionQualification; // 액션이 이미 가진 자격은 보존하고 출처 자격과 모두 충족해야 한다
                if (captured.Source != null && captured.EffectClass != TriggerEffectClass.Death && action.QualificationSource == null)
                    action.QualificationSource = captured.Source;
                action.ExecutionQualification = existing == null
                    ? (System.Func<BattleContext, bool>)(c => IsExecutionQualified(c, captured, capturedInfo))
                    : c => existing(c) && IsExecutionQualified(c, captured, capturedInfo);
                if (ctx.Queue.EnqueueTrigger(action)) registered++;
                else if (ctx.Queue.EmergencyStopped) break;
            }
            return registered;
        }

        private static bool IsRegistrationQualified(BattleContext ctx, TriggerSubscription sub, TriggerEventInfo info)
        {
            if (!IsSameAbilityStage(sub)) return false;
            switch (sub.EffectClass)
            {
                case TriggerEffectClass.Kill:
                    if (sub.Source == null || !ReferenceEquals(sub.Source, info.Killer)) return false;
                    if (info.IsSacrifice) return false;
                    return IsKillerQualified(ctx, sub, info);
                case TriggerEffectClass.Death:
                    if (sub.Source == null || !ReferenceEquals(sub.Source, info.Subject)) return false;
                    return IsDeathSourceQualified(ctx, sub, info);
                default:
                    return IsLivingSourceQualified(ctx, sub);
            }
        }

        private static bool IsExecutionQualified(BattleContext ctx, TriggerSubscription sub, TriggerEventInfo info)
        {
            if (!sub.IsActive || !IsSameAbilityStage(sub)) return false;
            switch (sub.EffectClass)
            {
                case TriggerEffectClass.Death:
                    return IsDeathSourceQualified(ctx, sub, info);
                case TriggerEffectClass.Kill:
                    if (sub.Source == null || info.IsSacrifice) return false;
                    return IsKillerQualified(ctx, sub, info);
                default:
                    return IsLivingSourceQualified(ctx, sub);
            }
        }

        /// <summary>
        /// 능력/단계 키 (`RD-10` §2, S03): 구독은 등록 시점 원천 정의의 능력이다. 같은 개체가 진화로 정의를 바꾸면 이전 단계 구독은 자격이 없다.
        /// </summary>
        private static bool IsSameAbilityStage(TriggerSubscription sub) =>
            sub.Source == null || sub.SourceDefinitionId == null || sub.Source.DataId == sub.SourceDefinitionId;

        private static bool IsLivingSourceQualified(BattleContext ctx, TriggerSubscription sub)
        {
            if (sub.Source == null) return true;
            if (sub.Source.IsDead) return false;
            // 사망 없이 전장을 떠난 개체(융합 재료 `RD-09` F08, 토큰 제거)는 퇴역 기록이다. 살아 있는 출처 효과를 더 내지 않는다.
            if (sub.Source.EntityId.HasValue && ctx.Ids != null
                && ctx.Ids.TryGetEntity(sub.Source.EntityId.Value, out var record) && record.Retired) return false;
            if (sub.SourceEntityId.HasValue
                && (!sub.Source.EntityId.HasValue || !sub.Source.EntityId.Value.Equals(sub.SourceEntityId.Value)))
            {
                return false;
            }
            return true;
        }

        private static bool IsDeathSourceQualified(BattleContext ctx, TriggerSubscription sub, TriggerEventInfo info)
        {
            // RD05-X11·X13 / FIX-014-03: 사망 효과는 현재 세션·현재 JU의 실제 DeathRecord와
            // 등록 시점 EntityId가 일치할 때만 자격이 있다. DeathRecord == null·EntityId 누락·타 세션·이전 JU·부활 EntityId 혼동 우회 금지.
            if (info.DeathRecord == null || !info.DeathRecord.EntityId.HasValue) return false;
            var recId = info.DeathRecord.EntityId.Value;
            if (sub.SourceEntityId.HasValue && !recId.Equals(sub.SourceEntityId.Value)) return false;
            if (!recId.SessionId.Equals(ctx.SessionId)) return false;
            if (!ctx.TryGetActiveJuDeathRecord(recId, out var active) || !ReferenceEquals(active, info.DeathRecord))
                return false;
            if (ctx.Events.HasActiveJu
                && (!info.DeathRecord.JuId.HasValue || !info.DeathRecord.JuId.Value.Equals(ctx.Events.ActiveJuId.Value)))
            {
                return false;
            }
            return true;
        }

        private static bool IsKillerQualified(BattleContext ctx, TriggerSubscription sub, TriggerEventInfo info)
        {
            var killer = sub.Source;
            if (killer == null) return false;
            bool sameLifeAlive = !killer.IsDead
                && (!sub.SourceEntityId.HasValue
                    || (killer.EntityId.HasValue && killer.EntityId.Value.Equals(sub.SourceEntityId.Value)));
            if (sameLifeAlive) return true;

            // RD05-X11 / U05-14 A / U05-16 A / FIX-014-03:
            // 사망한(또는 부활로 생애가 바뀐) 처치자는 실제 현재 JU 사망 기록과 대상 사망 기록이
            // 동일 세션·동일 JU·동일 DamageGroupId일 때만 자격이 있다.
            if (info.DeathRecord == null || !info.DeathRecord.EntityId.HasValue) return false;
            var victimId = info.DeathRecord.EntityId.Value;
            if (!victimId.SessionId.Equals(ctx.SessionId)) return false;
            if (!ctx.TryGetActiveJuDeathRecord(victimId, out var victimActive) || !ReferenceEquals(victimActive, info.DeathRecord))
                return false;

            var killerId = sub.SourceEntityId ?? killer.EntityId;
            if (!killerId.HasValue || !killerId.Value.SessionId.Equals(ctx.SessionId)) return false;
            if (!ctx.TryGetActiveJuDeathRecord(killerId.Value, out var killerDeath)) return false;
            if (killerDeath.DamageGroupId != info.DeathRecord.DamageGroupId) return false;

            if (ctx.Events.HasActiveJu)
            {
                var juId = ctx.Events.ActiveJuId.Value;
                if (!info.DeathRecord.JuId.HasValue || !info.DeathRecord.JuId.Value.Equals(juId)) return false;
                if (!killerDeath.JuId.HasValue || !killerDeath.JuId.Value.Equals(juId)) return false;
            }
            return true;
        }

        private static int Rank(TriggerEffectClass c) => c == TriggerEffectClass.Kill ? 0 : c == TriggerEffectClass.Death ? 1 : 2;

        private static int CompareOrder(TriggerSubscription a, TriggerSubscription b)
        {
            int c = Rank(a.EffectClass).CompareTo(Rank(b.EffectClass));
            if (c != 0) return c;
            bool ae = a.Source?.EntityId.HasValue == true, be = b.Source?.EntityId.HasValue == true;
            if (ae != be) return ae ? -1 : 1; // 개체 출처가 먼저
            if (ae) // 등장 순서 = 개체 ID 발급 순 (`RD05-E06`)
            {
                c = a.Source.EntityId.Value.Sequence.CompareTo(b.Source.EntityId.Value.Sequence);
                if (c != 0) return c;
            }
            return a.Ordinal.CompareTo(b.Ordinal); // 같은 출처 안의 최종 안정화
        }

        /// <summary>유닛이 죽을 때 (칸에서 빠지기 직전, `09` §5). isSacrifice = 희생으로 죽음.</summary>
        public event System.Action<BattleContext, RuntimeUnit, bool> UnitDied;

        /// <summary>아군 몬스터가 칸에 놓인 뒤.</summary>
        public event System.Action<BattleContext, RuntimeMonster> AllySummoned;

        /// <summary>
        /// 아군 몬스터의 커맨드 공격 1회가 처리된 뒤 (D-70). killed = 이 공격 피해로 대상이 죽음.
        /// 구독자는 Trigger 큐에 넣으므로 공격 피해 다음에 실행된다.
        /// </summary>
        public event System.Action<BattleContext, RuntimeMonster, RuntimeUnit, bool> AllyAttacked;

        internal void RaiseAllyAttacked(BattleContext ctx, RuntimeMonster attacker, RuntimeUnit target, bool killed)
        {
            AllyAttacked?.Invoke(ctx, attacker, target, killed);
            Dispatch(ctx, new TriggerEventInfo(TriggerEventKind.AllyAttacked, target) { Actor = attacker });
        }

        /// <summary>적의 공격 피해 1건이 아군 몬스터·플레이어에게 처리된 뒤 (틱 제외, D-76 "피격"). Shield가 다 막아도 알린다.</summary>
        public event System.Action<BattleContext, RuntimeEnemy, RuntimeUnit> EnemyAttackHit;

        internal void RaiseEnemyAttackHit(BattleContext ctx, RuntimeEnemy attacker, RuntimeUnit target)
        {
            EnemyAttackHit?.Invoke(ctx, attacker, target);
            Dispatch(ctx, new TriggerEventInfo(TriggerEventKind.EnemyAttackHit, target) { Actor = attacker });
        }

        // 레거시 C# 이벤트 구독자를 먼저 호출한 뒤 결정적 구독을 등록한다 (기존 호출부·리플렉션 테스트 호환).
        internal void RaiseUnitDied(BattleContext ctx, RuntimeUnit unit, bool isSacrifice)
        {
            UnitDied?.Invoke(ctx, unit, isSacrifice);
            Dispatch(ctx, new TriggerEventInfo(TriggerEventKind.UnitDied, unit) { IsSacrifice = isSacrifice });
        }

        /// <summary>
        /// 공식 칸 해제 시점의 사망 트리거 등록 (`RD05-F08` 3, `RD05-X07`, `U05-8 A`, `FIX-014-02`).
        /// 처치 효과(Kill + 레거시 Kill) → 사망 효과(Death + 레거시 Death) → 그 밖의 효과(Other, 등장 순서) → 레거시 UnitDied(부활·감시·유물) 순으로 등록한다.
        /// </summary>
        internal void RaiseUnitDiedWithRecord(
            BattleContext ctx,
            DeathRecord record,
            RuntimeUnit unit,
            RuntimeUnit killer,
            bool killerDiedInSameBundle,
            System.Action<BattleContext> enqueueLegacyKillEffects = null,
            System.Action<BattleContext> enqueueLegacyDeathEffects = null)
        {
            bool isSacrifice = record != null && record.Kind == DeathKind.Sacrifice;
            var info = new TriggerEventInfo(TriggerEventKind.UnitDied, unit)
            {
                Killer = isSacrifice ? null : killer,
                IsSacrifice = isSacrifice,
                KillerDiedInSameBundle = !isSacrifice && killerDiedInSameBundle,
                DeathRecord = record
            };
            DispatchCore(ctx, info, TriggerEffectClass.Kill);
            if (!ctx.Queue.EmergencyStopped) enqueueLegacyKillEffects?.Invoke(ctx);
            if (!ctx.Queue.EmergencyStopped) DispatchCore(ctx, info, TriggerEffectClass.Death);
            if (!ctx.Queue.EmergencyStopped) enqueueLegacyDeathEffects?.Invoke(ctx);
            if (!ctx.Queue.EmergencyStopped) DispatchCore(ctx, info, TriggerEffectClass.Other);
            if (!ctx.Queue.EmergencyStopped)
            {
                ctx.SuppressLegacyDeathInUnitDied = true;
                try
                {
                    UnitDied?.Invoke(ctx, unit, isSacrifice);
                }
                finally
                {
                    ctx.SuppressLegacyDeathInUnitDied = false;
                }
            }
        }

        internal void RaiseAllySummoned(BattleContext ctx, RuntimeMonster m)
        {
            AllySummoned?.Invoke(ctx, m);
            Dispatch(ctx, new TriggerEventInfo(TriggerEventKind.AllySummoned, m));
        }

        /// <summary>
        /// 부활 배치 뒤 (`RD08-R06`). 소환 사건이 아니므로 <see cref="AllySummoned"/>(OnSummon)는 발동하지 않는다.
        /// "부활 시" 효과는 HOL 소유 효과만 이 사건에 등록한다.
        /// </summary>
        internal void RaiseAllyRevived(BattleContext ctx, RuntimeMonster m)
        {
            Dispatch(ctx, new TriggerEventInfo(TriggerEventKind.AllyRevived, m));
        }

        /// <summary>
        /// 융합 성공 1회 (`RD-09` F10의 "융합 사건", §8). 주체는 전장 결과 개체, 손패 결과면 null이다.
        /// 결과의 이후 소환은 이 사건을 다시 내지 않는다. "융합 시" 효과는 이 사건에만 등록한다.
        /// </summary>
        internal void RaiseAllyFused(BattleContext ctx, RuntimeMonster fieldResult)
        {
            Dispatch(ctx, new TriggerEventInfo(TriggerEventKind.AllyFused, fieldResult));
        }

        /// <summary>
        /// 진화 전이 1회 (`RD-09` §7 R3-D): 이전 단계 능력 제거·새 단계 등록을 마친 뒤 발행한다. 주체는 같은 개체다.
        /// 명시적 BEA·NEU 소유 진화 전용 효과만 이 사건에 등록한다. 소환·사망 사건이 아니다.
        /// </summary>
        internal void RaiseAllyEvolved(BattleContext ctx, RuntimeMonster m)
        {
            Dispatch(ctx, new TriggerEventInfo(TriggerEventKind.AllyEvolved, m));
        }

        /// <summary>
        /// 적 배치(충원 또는 소환) 완료 시 등장 효과를 Trigger 큐에 등록한다 (`RD05-F08` 4, `RD05-F11` ⑤).
        /// </summary>
        internal void RaiseEnemySpawned(BattleContext ctx, RuntimeEnemy enemy, bool isReinforcement, SlotPosition slot)
        {
            Dispatch(ctx, new TriggerEventInfo(TriggerEventKind.EnemySpawned, enemy)
            {
                IsReinforcement = isReinforcement,
                SpawnSlot = slot
            });
            ctx.Traps.OnEnemySpawned(enemy);
        }
    }

    public enum TriggerEventKind { UnitDied, AllySummoned, AllyAttacked, EnemyAttackHit, EnemySpawned, AllyRevived, AllyFused, AllyEvolved, AllyActualHealed }

    /// <summary>같은 사건에서의 등록 순서 분류 (`RD05-X07`): 처치 → 사망 → 그 밖.</summary>
    public enum TriggerEffectClass { Kill, Death, Other }

    /// <summary>트리거 사건 정보. 사망 기록의 자격·출처 정보(누가·처치자)만 싣는다 (`RD05-X10`).</summary>
    public sealed class TriggerEventInfo
    {
        public TriggerEventKind Kind { get; }
        /// <summary>사건의 주체 (죽은 유닛, 소환된 유닛, 공격받은 대상 등).</summary>
        public RuntimeUnit Subject { get; }
        public RuntimeUnit Actor { get; set; }
        public RuntimeUnit Killer { get; set; }
        public bool IsSacrifice { get; set; }
        /// <summary>처치자가 대상과 같은 피해 묶음에서 사망했다 (`RD05-X11`, U05-16).</summary>
        public bool KillerDiedInSameBundle { get; set; }
        /// <summary>사망 확정 시점에 생성된 불변 사망 기록 (`RD05-X02`, `T5-31`). UnitDied 사건에서 공급된다.</summary>
        public DeathRecord DeathRecord { get; set; }
        /// <summary>적 등장 사건이 대기열 충원에 의한 것인지 (`RD05-F11` ⑤, `IMP-015`).</summary>
        public bool IsReinforcement { get; set; }
        /// <summary>적 등장 사건에서 배치된 전장 슬롯 (`IMP-015`).</summary>
        public SlotPosition? SpawnSlot { get; set; }

        public TriggerEventInfo(TriggerEventKind kind, RuntimeUnit subject)
        {
            Kind = kind;
            Subject = subject;
        }
    }

    public sealed class TriggerSubscription
    {
        public TriggerEventKind Kind { get; }
        public TriggerEffectClass EffectClass { get; }
        public RuntimeUnit Source { get; }
        /// <summary>구독 등록 시점의 출처 개체 ID (`FIX-014-03`: 부활로 새 EntityId를 받은 개체와 기존 구독을 구분).</summary>
        public BattleEntityId? SourceEntityId { get; }
        /// <summary>구독 등록 시점의 출처 정의 = 능력/단계 키 (`RD-10` §2, S03). 진화 전이 뒤 이전 단계 구독을 구분한다.</summary>
        public string SourceDefinitionId { get; }
        public bool IsActive { get; private set; } = true;
        internal System.Func<BattleContext, TriggerEventInfo, BattleAction> Handler { get; }
        internal int Ordinal { get; }
        internal TriggerBus Owner { get; }

        internal TriggerSubscription(TriggerBus owner, TriggerEventKind kind, TriggerEffectClass cls, RuntimeUnit source,
            System.Func<BattleContext, TriggerEventInfo, BattleAction> handler, int ordinal)
        {
            Owner = owner; Kind = kind; EffectClass = cls; Source = source; SourceEntityId = source?.EntityId; SourceDefinitionId = source?.DataId; Handler = handler; Ordinal = ordinal;
        }

        internal void Deactivate() => IsActive = false;
    }

    /// <summary>
    /// 효과 한 덩어리를 큐에서 실행하는 액션. 카드·몬스터 효과가 "이 순서로 이 일을 한다"를 큐에 넣을 때 쓴다.
    /// 실행 내용은 BattleContext의 공개 기능(피해·회복·상태·드로우)만 쓴다.
    /// </summary>
    public sealed class EffectAction : BattleAction
    {
        private readonly BattleActionType _type;
        private readonly System.Action<BattleContext> _run;
        private readonly string _label;

        public EffectAction(BattleActionType type, string label, System.Action<BattleContext> run)
        {
            _type = type;
            _label = label;
            _run = run;
        }

        public override BattleActionType Type => _type;

        public override void Execute(BattleContext context)
        {
            _run(context);
            OfficialRelicEffects.FlushShieldGrants(context);
            OfficialRelicEffects.FlushAllyHeals(context);
        }

        public override string ToString() => _label;
    }
}
