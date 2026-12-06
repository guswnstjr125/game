using System.Collections.Generic;

namespace DarkLegion.Core
{
    /// <summary>
    /// Main·Trigger·Death 세 큐 (`06` §9). Main 액션 1회 실행 직후
    /// Death → Trigger 순으로 비우고, Trigger 1건마다 Death를 다시 비운다.
    /// </summary>
    public sealed class QueueProcessor
    {
        private readonly Queue<BattleAction> _main = new Queue<BattleAction>();
        private readonly Queue<BattleAction> _trigger = new Queue<BattleAction>();
        private readonly Queue<BattleAction> _death = new Queue<BattleAction>();
        private readonly BattleContext _context;

        /// <summary>실행·취소·비상 정리를 알리는 로깅 훅. 연출(Presentation)은 이것을 구독하지 않고 PresentationEvent를 쓴다.</summary>
        public event System.Action<string> Log;

        /// <summary>한도 초과로 비상 정리를 했는지. 전투는 강제 종료 대상이 된다 (`06` §9.5).</summary>
        public bool EmergencyStopped { get; private set; }

        public int TotalEnqueued { get; private set; }

        internal void WriteLog(string message) => Log?.Invoke(message);

        public QueueProcessor(BattleContext context)
        {
            _context = context;
        }

        public int MainCount => _main.Count;
        public int TriggerCount => _trigger.Count;
        public int DeathCount => _death.Count;

        /// <summary>트리거 액션. 깊이가 MaxTriggerDepth를 넘으면 넣지 않는다.</summary>
        public bool EnqueueTrigger(BattleAction action)
        {
            if (_context.IsDeliveringEvents) throw new System.InvalidOperationException("cannot enqueue trigger action during read-only event sink delivery");
            if (action.TriggerDepth > BattleLimits.MaxTriggerDepth)
            {
                Log?.Invoke($"[Queue] trigger depth {action.TriggerDepth} > {BattleLimits.MaxTriggerDepth}, dropped {action}");
                if (_context.Events.HasActiveJu)
                {
                    int? cause = action.CauseEventSequence ?? _context.Events.CurrentCauseSequence;
                    _context.Events.RecordEvent(
                        stage: cause.HasValue ? BattleEventStage.Derived : BattleEventStage.Primary,
                        kind: BattleEventKind.Diagnostic,
                        source: BattleEventSource.Diagnostic,
                        causeSequence: cause,
                        detailCode: $"MaxTriggerDepthExceeded:{action}");
                }
                return false;
            }
            Enqueue(_trigger, action, inheritCause: true);
            return true;
        }

        public void EnqueueMain(BattleAction action)
        {
            if (_context.IsDeliveringEvents) throw new System.InvalidOperationException("cannot enqueue main action during read-only event sink delivery");
            Enqueue(_main, action, inheritCause: false);
        }

        public void EnqueueDeath(BattleAction action)
        {
            if (_context.IsDeliveringEvents) throw new System.InvalidOperationException("cannot enqueue death action during read-only event sink delivery");
            Enqueue(_death, action, inheritCause: true);
        }

        private void Enqueue(Queue<BattleAction> queue, BattleAction action, bool inheritCause)
        {
            if (EmergencyStopped) return;
            if (inheritCause && _context.Events.HasActiveJu && !action.CauseEventSequence.HasValue && _context.Events.CurrentCauseSequence.HasValue)
            {
                action.CauseEventSequence = _context.Events.CurrentCauseSequence.Value;
            }
            TotalEnqueued++;
            // 한도는 한 번에 쌓인 수다. 전투 전체 누적으로 세면 긴 전투가 비상 정지된다 (`06` §9.5)
            if (_main.Count + _trigger.Count + _death.Count >= BattleLimits.MaxQueueCount)
            {
                EmergencyCleanup($"queue count > {BattleLimits.MaxQueueCount}");
                return;
            }
            queue.Enqueue(action);
        }

        public void Process()
        {
            if (_context.IsDeliveringEvents) throw new System.InvalidOperationException("cannot process action queue during read-only event sink delivery");
            while (_main.Count > 0 && !EmergencyStopped)
            {
                Run(_main.Dequeue());
                FlushDeath();
                FlushTrigger();
            }
            FlushDeath();
            // Main 액션 없이 들어온 트리거 (턴 시작 드로우의 저주 등, D-75)
            FlushTrigger();
        }

        private void FlushDeath()
        {
            while (_death.Count > 0 && !EmergencyStopped)
            {
                Run(_death.Dequeue());
            }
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

        private void Run(BattleAction action)
        {
            if (action.IsCancelled)
            {
                Log?.Invoke($"[Queue] cancelled {action}");
                if (_context.Events.HasActiveJu)
                {
                    int? cause = action.CauseEventSequence ?? _context.Events.CurrentCauseSequence;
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
            try
            {
                action.Execute(_context);
            }
            finally
            {
                if (pushedSeq.HasValue) _context.Events.PopCause(pushedSeq.Value);
            }
        }

        private void EmergencyCleanup(string reason)
        {
            EmergencyStopped = true;
            _main.Clear();
            _trigger.Clear();
            _death.Clear();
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
