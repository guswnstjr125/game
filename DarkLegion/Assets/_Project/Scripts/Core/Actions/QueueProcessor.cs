using System.Collections.Generic;

namespace DarkLegion.Core
{
    /// <summary>
    /// Main·Death·Trigger 세 큐 (`06` §9, `RD-01` §3.3·§6.1, `RD-05` §10.4 `RD05-F07`~`F13`).
    /// 각 큐는 FIFO이며 Main 1건 → Death 전부 → Trigger 1건마다 Death 전부 순으로 처리한다.
    /// 꼬리 Flush 중 파생 Main·Death·Trigger가 생기면 3개 큐가 모두 빌 때까지 재처리한다 (FIX-02).
    /// </summary>
    public sealed class QueueProcessor
    {
        /// <summary>큐 항목. 등록 시 검증·확정한 트리거 깊이를 항목별로 보존한다 (등록 뒤 <see cref="BattleAction.TriggerDepth"/>가 바뀌어도 실행 깊이는 불변).</summary>
        private readonly struct Entry
        {
            public readonly BattleAction Action;
            public readonly int Depth;
            public Entry(BattleAction action, int depth) { Action = action; Depth = depth; }
        }

        private readonly Queue<Entry> _main = new Queue<Entry>();
        private readonly Queue<Entry> _trigger = new Queue<Entry>();
        private readonly Queue<Entry> _death = new Queue<Entry>();
        private readonly BattleContext _context;
        private int _processDepth;
        private int _executeAttempts;

        /// <summary>실행·취소·비상 정리를 알리는 로깅 훅. 연출(Presentation)은 이것을 구독하지 않고 PresentationEvent를 쓴다.</summary>
        public event System.Action<string> Log;

        /// <summary>한도 초과로 비상 정리를 했는지. 전투는 강제 종료 대상이 된다 (`06` §9.5).</summary>
        public bool EmergencyStopped { get; private set; }

        public int TotalEnqueued { get; private set; }
        /// <summary>취소되지 않고 실제로 실행된 행동 수 (전투 전체 누적). 실행 시도 예산과는 다른 값이다.</summary>
        public int TotalExecuted { get; private set; }

        /// <summary>
        /// 현재(또는 마지막) 가장 바깥 <see cref="Process()"/>의 실행 시도 수 (`RD01-B01`).
        /// 취소된 행동도 세고, 중첩 Process는 같은 값을 쓴다. 최상위 Process가 시작될 때만 0으로 시작한다.
        /// </summary>
        public int ExecuteAttempts => _executeAttempts;

        internal void WriteLog(string message) => Log?.Invoke(message);

        public QueueProcessor(BattleContext context)
        {
            _context = context;
        }

        public int MainCount => _main.Count;
        public int TriggerCount => _trigger.Count;
        public int DeathCount => _death.Count;
        public int PendingCount => _main.Count + _death.Count + _trigger.Count;
        public bool HasPendingActions => PendingCount > 0;
        public bool IsProcessing => _processDepth > 0;

        /// <summary>전투 세션 종료 정리 시 대기 중인 액션을 비상 중단 플래그 변경 없이 비운다 (`IMP-009`).</summary>
        internal void ClearPending()
        {
            _main.Clear();
            _trigger.Clear();
            _death.Clear();
        }

        /// <summary>지금 실행 중인 액션의 트리거 깊이. 바깥 행동 처리는 0이라 거기서 등록된 효과는 1이다 (`RD05-F12`).</summary>
        public int CurrentTriggerDepth { get; private set; }

        /// <summary>트리거 액션. 깊이가 MaxTriggerDepth를 넘으면 넣지 않는다.</summary>
        public bool EnqueueTrigger(BattleAction action)
        {
            if (action == null) throw new System.ArgumentNullException(nameof(action));
            if (_context.IsReadOnlyCallback) throw new System.InvalidOperationException("cannot enqueue trigger action during read-only callback");
            if (EmergencyStopped) return false;
            // 공통 깊이 전파 (`RD05-F12`): 등록한 효과 깊이 + 1. 낮게 지정하거나 설정하지 않은 호출은 올려 받고,
            // 이미 올바르게(또는 더 높게) 지정된 깊이는 다시 더하지 않는다.
            int depth = System.Math.Max(action.TriggerDepth, CurrentTriggerDepth + 1);
            if (depth > BattleLimits.MaxTriggerDepth)
            {
                // RD05-B04: 깊이 33은 해당 트리거만 버리지 않고 비상 중단한다.
                EmergencyCleanup($"trigger depth {depth} > {BattleLimits.MaxTriggerDepth}");
                return false;
            }
            return Enqueue(_trigger, action, depth, inheritCause: true);
        }

        public void EnqueueMain(BattleAction action) => TryEnqueueMain(action);

        internal bool TryEnqueueMain(BattleAction action)
        {
            if (action == null) throw new System.ArgumentNullException(nameof(action));
            if (_context.IsReadOnlyCallback) throw new System.InvalidOperationException("cannot enqueue main action during read-only callback");
            return Enqueue(_main, action, System.Math.Max(action.TriggerDepth, CurrentTriggerDepth), inheritCause: true);
        }

        public void EnqueueDeath(BattleAction action)
        {
            if (action == null) throw new System.ArgumentNullException(nameof(action));
            if (_context.IsReadOnlyCallback) throw new System.InvalidOperationException("cannot enqueue death action during read-only callback");
            Enqueue(_death, action, System.Math.Max(action.TriggerDepth, CurrentTriggerDepth), inheritCause: true);
        }

        /// <summary>큐에 실제로 넣었으면 true. 비상 정지 중이거나 한도로 거부되면 false (`RD05-B02`)</summary>
        private bool Enqueue(Queue<Entry> queue, BattleAction action, int depth, bool inheritCause)
        {
            if (EmergencyStopped || _context.BlocksNormalInput) return false;
            if (action.Origin == null) action.Origin = _context.CurrentOrigin;
            if (!action.MeasurementSource.IsKnown) action.MeasurementSource = _context.CurrentMeasurementSource;
            if (action is DamageAction hit && action.Origin?.CardInstanceId.HasValue == true)
                hit.CardTargetId ??= hit.Target?.EntityId;
            if (inheritCause && _context.Events.HasActiveJu && !action.CauseEventSequence.HasValue && _context.Events.CurrentCauseSequence.HasValue)
            {
                action.CauseEventSequence = _context.Events.CurrentCauseSequence.Value;
            }
            // 한도는 한 번에 쌓인 수다. 전투 전체 누적으로 세면 긴 전투가 비상 정지된다 (`06` §9.5)
            if (_main.Count + _trigger.Count + _death.Count >= BattleLimits.MaxQueueCount)
            {
                EmergencyCleanup($"queue count > {BattleLimits.MaxQueueCount}");
                return false;
            }
            TotalEnqueued++;
            queue.Enqueue(new Entry(action, depth)); // 파생 Main·Death는 만든 효과의 깊이를 잇는다
            return true;
        }

        public void Process() => Process(onQueuesDrained: null);

        /// <summary>
        /// Main·Death·Trigger 3개 큐가 모두 비거나 비상 중단될 때까지 결정적 FIFO 순서로 처리한다.
        /// <paramref name="onQueuesDrained"/>가 지정된 경우 3개 큐가 모두 비었을 때만 호출되며(`RD05-F11`·`F13`),
        /// 그 콜백이 새 액션을 등록하면 다시 3개 큐가 모두 빌 때까지 반복한다.
        /// </summary>
        public void Process(System.Action<BattleContext> onQueuesDrained)
        {
            if (_context.IsReadOnlyCallback) throw new System.InvalidOperationException("cannot process action queue during read-only callback");
            if (_context.BlocksNormalInput) return;
            if (_processDepth == 0) _executeAttempts = 0; // 가장 바깥 Process만 새 예산 (중첩은 공유)
            _processDepth++;
            try
            {
                do
                {
                    do
                    {
                        while (_main.Count > 0 && !EmergencyStopped)
                        {
                            Run(_main.Dequeue());
                            FlushDeath();
                            FlushTrigger();
                        }
                        if (!EmergencyStopped)
                        {
                            FlushDeath();
                            // Main 액션 없이 들어온 트리거 (턴 시작 드로우의 저주 등, D-75)
                            FlushTrigger();
                        }
                    } while (HasPendingActions && !EmergencyStopped);

                    if (_processDepth == 1 && !EmergencyStopped)
                    {
                        OfficialRelicEffects.FlushAllyHeals(_context);
                        if (HasPendingActions) continue;
                    }

                    if (_processDepth == 1 && !EmergencyStopped)
                        OfficialRelicEffects.OnCardEffectsResolved(_context);

                    if (_processDepth == 1 && !EmergencyStopped && !HasPendingActions)
                    {
                        // RD05-F11: Main·Death·Trigger 3개 큐가 모두 비었을 때만 대기열 즉시 충원 단계 실행.
                        _context.ProcessPendingReinforcements();
                    }

                    if (onQueuesDrained != null && !EmergencyStopped && !HasPendingActions)
                    {
                        onQueuesDrained(_context);
                    }
                } while (HasPendingActions && !EmergencyStopped);
                // JU 안의 Process는 중간 호출일 수 있다. 카드 정착은 JU 경계가 맡는다.
                if (_processDepth == 1 && !_context.Events.HasActiveJu && !_context.BlocksNormalInput)
                    _context.Player?.Deck?.FinishUses();
            }
            finally
            {
                if (_processDepth == 1)
                {
                    OfficialRelicEffects.FlushShieldGrants(_context);
                    OfficialRelicEffects.FlushAllyHeals(_context);
                }
                _processDepth--;
            }
        }

        private void FlushDeath()
        {
            while (_death.Count > 0 && !EmergencyStopped)
            {
                Run(_death.Dequeue());
            }
            // 본체 HP를 바꾼 피해 묶음과 그 사망 처리가 끝난 직후, 후속 트리거 효과보다 먼저 페이즈를 본다 (RD16 §9).
            if (!EmergencyStopped) _context.CheckBossPhases();
        }

        private void FlushTrigger()
        {
            int iterations = 0;
            while (_trigger.Count > 0 && !EmergencyStopped)
            {
                if (++iterations > BattleLimits.MaxTriggerIterationsPerFlush)
                {
                    EmergencyCleanup($"trigger iterations > {BattleLimits.MaxTriggerIterationsPerFlush}");
                    return;
                }
                Run(_trigger.Dequeue());
                FlushDeath();
            }
        }

        private void Run(Entry entry)
        {
            var action = entry.Action;
            // 실행 시도 예산: 취소 여부를 검사하기 전에 센다 (`RD01-B01`). 1,001번째 시도는 실행하지 않는다.
            if (++_executeAttempts > BattleLimits.MaxExecutePerProcess)
            {
                EmergencyCleanup($"execute attempts > {BattleLimits.MaxExecutePerProcess}");
                return;
            }
            bool disqualified = false;
            if (!action.IsCancelled && action.ExecutionQualification != null && !action.ExecutionQualification(_context))
            {
                disqualified = true;
                action.Cancel(); // 실행 자격 상실: 그 효과만 실행하지 않는다 (`RD05-X11`)
            }
            // 자격 검사 콜백이 중첩 Process·한도 초과로 비상 중단을 일으켰다면 아직 시작하지 않은 이 행동은 실행하지 않는다.
            if (EmergencyStopped) return;
            if (action.IsCancelled)
            {
                Log?.Invoke($"[Queue] cancelled {action}");
                if (EmergencyStopped) return; // 로그 콜백이 비상 중단을 일으켰다면 취소 진단을 더하지 않는다
                if (_context.Events.HasActiveJu)
                {
                    // RD05-X11 / RD05-X13: 출처 사망으로 자격을 잃어 취소된 경우 원인은 현재 JU의 사망 확정 사건이다.
                    // 이전 JU의 사망 사건 순번은 잘못 참조하지 않는다 (`IMP-014` §4.4).
                    int? deathCause = disqualified ? action.QualificationSource?.DeathEventSequence : null;
                    if (deathCause.HasValue && !_context.Events.ContainsEventInActiveJu(deathCause.Value))
                    {
                        deathCause = null;
                    }
                    int? cause = deathCause
                        ?? action.CauseEventSequence
                        ?? _context.Events.CurrentCauseSequence;
                    _context.Events.RecordEvent(
                        stage: cause.HasValue ? BattleEventStage.Derived : BattleEventStage.Primary,
                        kind: BattleEventKind.Diagnostic,
                        source: BattleEventSource.Diagnostic,
                        causeSequence: cause,
                        detailCode: $"Cancelled:{action}");
                }
                return;
            }
            Log?.Invoke($"[Queue] execute {action}");
            if (EmergencyStopped) return; // 로그 콜백이 비상 중단을 일으킨 경우도 같다 (이미 센 실행 시도는 유지)
            TotalExecuted++;

            bool emitsOwnEvent = action is DamageAction || action is DeathAction || action is SummonAction;
            int? pushedSeq = null;
            if (_context.Events.HasActiveJu && !emitsOwnEvent)
            {
                int? cause = action.CauseEventSequence ?? _context.Events.CurrentCauseSequence;
                var ev = _context.Events.RecordEvent(
                    stage: cause.HasValue ? BattleEventStage.Derived : BattleEventStage.Primary,
                    kind: BattleEventKind.ActionExecuted,
                    source: cause.HasValue ? BattleEventSource.Trigger : BattleEventSource.System,
                    causeSequence: cause,
                    detailCode: action.ToString());
                _context.Events.PushCause(ev.Sequence);
                pushedSeq = ev.Sequence;
            }
            int previousDepth = CurrentTriggerDepth;
            var previousOrigin = _context.CurrentOrigin;
            var previousMeasured = _context.CurrentMeasurementSource;
            CurrentTriggerDepth = entry.Depth;
            try
            {
                _context.CurrentOrigin = action.Origin ?? previousOrigin;
                if (action.MeasurementSource.IsKnown) _context.CurrentMeasurementSource = action.MeasurementSource;
                action.Execute(_context);
            }
            finally
            {
                _context.CurrentOrigin = previousOrigin;
                _context.CurrentMeasurementSource = previousMeasured;
                CurrentTriggerDepth = previousDepth;
                if (pushedSeq.HasValue) _context.Events.PopCause(pushedSeq.Value);
            }
        }

        /// <summary>
        /// 충원 등 3큐 꼬리 단계 작업도 실행 시도 예산(`MaxExecutePerProcess`)에 포함하여
        /// 무한 충원·등장 연쇄 시 비상 중단 안전 상한을 보장한다 (`IMP-005`·`IMP-015`).
        /// </summary>
        internal bool TryConsumeExecutionBudget(string reason)
        {
            if (EmergencyStopped) return false;
            if (++_executeAttempts > BattleLimits.MaxExecutePerProcess)
            {
                EmergencyCleanup($"{reason} execute attempts > {BattleLimits.MaxExecutePerProcess}");
                return false;
            }
            return true;
        }

        /// <summary>
        /// 큐 밖에서 바로 처리하는 효과 하나(선언형 함정, 상세 설계 §6.3.2). 등록한 트리거와 같은 깊이·실행 예산을 쓴다.
        /// 여기서 생긴 사망·트리거는 큐에 남아 다음 <see cref="Process()"/>가 처리한다.
        /// </summary>
        internal void RunNested(string reason, System.Action body)
        {
            int depth = CurrentTriggerDepth + 1;
            if (depth > BattleLimits.MaxTriggerDepth)
            {
                EmergencyCleanup($"trigger depth {depth} > {BattleLimits.MaxTriggerDepth}");
                return;
            }
            if (_processDepth == 0) _executeAttempts = 0; // 큐 밖의 효과도 자기 예산으로 시작한다
            if (!TryConsumeExecutionBudget(reason)) return;
            TotalExecuted++;
            int previous = CurrentTriggerDepth;
            CurrentTriggerDepth = depth;
            try { body(); }
            finally { CurrentTriggerDepth = previous; }
        }

        internal void EmergencyCleanup(string reason)
        {
            if (EmergencyStopped) return; // 비상 중단 진단은 한 번만 남긴다
            EmergencyStopped = true;
            _main.Clear();
            _trigger.Clear();
            _death.Clear();
            _context.DiscardSacrificeSessionOnEmergency();
            if (_context.Events.HasActiveJu)
            {
                int? cause = _context.Events.CurrentCauseSequence;
                _context.Events.RecordEvent(
                    stage: cause.HasValue ? BattleEventStage.Derived : BattleEventStage.Primary,
                    kind: BattleEventKind.EmergencyStopped,
                    source: BattleEventSource.System,
                    causeSequence: cause,
                    detailCode: reason);
            }
            Log?.Invoke($"[Queue] EMERGENCY: {reason} (seed {_context.Random.Seed})");
        }
    }
}
