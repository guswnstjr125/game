using System.Collections.Generic;

namespace DarkLegion.Core
{
    /// <summary>
    /// Main·Trigger·Death 세 큐 (`06` §9). Main 액션 1회 실행 직후
    /// Death → Trigger 순으로 비우고, Trigger 1건마다 Death를 다시 비운다.
    /// 꼬리 Flush가 만든 Main도 같은 호출에서 처리하고(FIX-02), 가장 바깥 호출 1회당 실행 시도는 1,000건까지다(FIX-04, D-95).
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

        public void EnqueueMain(BattleAction action) => Enqueue(_main, action);

        public void EnqueueDeath(BattleAction action) => Enqueue(_death, action);

        /// <summary>트리거 액션. 깊이가 MaxTriggerDepth를 넘으면 넣지 않는다.</summary>
        public bool EnqueueTrigger(BattleAction action)
        {
            if (action.TriggerDepth > BattleLimits.MaxTriggerDepth)
            {
                Log?.Invoke($"[Queue] trigger depth {action.TriggerDepth} > {BattleLimits.MaxTriggerDepth}, dropped {action}");
                return false;
            }
            return Enqueue(_trigger, action);
        }

        private bool Enqueue(Queue<BattleAction> queue, BattleAction action)
        {
            if (EmergencyStopped) return false;
            // 한도는 한 번에 쌓인 수다. 전투 전체 누적으로 세면 긴 전투가 비상 정지된다 (`06` §9.5)
            if (_main.Count + _trigger.Count + _death.Count >= BattleLimits.MaxQueueCount)
            {
                EmergencyCleanup($"queue count > {BattleLimits.MaxQueueCount}");
                return false;
            }
            queue.Enqueue(action);
            TotalEnqueued++;
            return true;
        }

        /// <summary>가장 바깥 Process에서 지금까지 꺼낸 실행 시도 수 (취소 포함, D-95).</summary>
        private int _executeAttempts;
        private int _processDepth;

        public void Process()
        {
            // 예산은 가장 바깥 호출에서만 새로 시작한다. 안쪽 호출은 같은 예산을 쓴다 (D-95)
            if (_processDepth == 0) _executeAttempts = 0;
            _processDepth++;
            try
            {
                // 꼬리 Flush가 새 Main을 만들면 같은 호출에서 다시 돈다 (FIX-02, D-91 1A)
                do
                {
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
                while (_main.Count + _death.Count + _trigger.Count > 0 && !EmergencyStopped);
            }
            finally
            {
                _processDepth--;
            }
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
            // 대기열이 작게 유지되는 연쇄도 실행 시도 수로 막는다. 초과 시도는 실행하지 않는다 (D-95, FIX-04)
            if (++_executeAttempts > BattleLimits.MaxExecutePerProcess)
            {
                EmergencyCleanup($"execute budget > {BattleLimits.MaxExecutePerProcess}");
                return;
            }
            if (action.IsCancelled)
            {
                Log?.Invoke($"[Queue] cancelled {action}");
                return;
            }
            Log?.Invoke($"[Queue] execute {action}");
            action.Execute(_context);
        }

        private void EmergencyCleanup(string reason)
        {
            EmergencyStopped = true;
            _main.Clear();
            _trigger.Clear();
            _death.Clear();
            Log?.Invoke($"[Queue] EMERGENCY: {reason} (seed {_context.Random.Seed})");
        }
    }
}
