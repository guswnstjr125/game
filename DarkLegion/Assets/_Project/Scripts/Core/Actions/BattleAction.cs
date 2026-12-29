namespace DarkLegion.Core
{
    public enum BattleActionType
    {
        Damage, Heal,
        ApplyStatus, RemoveStatus,
        Draw, Discard, Exhaust, MoveCard,
        GainCrystal,
        Summon, Sacrifice,
        Death, Destroy,
        Trigger
    }

    /// <summary>
    /// 모든 전투 상태 변화의 단위 (`06` §8). 직접 실행하지 않고 <see cref="QueueProcessor"/>에 넣는다.
    /// </summary>
    public abstract class BattleAction
    {
        public abstract BattleActionType Type { get; }

        /// <summary>트리거가 만든 액션의 중첩 깊이. TriggerBus가 Enqueue할 때 검사한다 (MaxTriggerDepth).</summary>
        public int TriggerDepth { get; set; }

        /// <summary>활성 JU 안에서 이 액션을 직접 유발한 사건 순번 (`RD-01` §4.4, `T5-48`).</summary>
        internal int? CauseEventSequence { get; set; }

        /// <summary>큐에 넣을 때의 효과 출처 (상태 변경 사건용).</summary>
        internal StatusOrigin Origin { get; set; }

        /// <summary>큐에 넣을 때의 측정용 원천. 관측자 전달에만 쓴다 (IMP-063 EXEC-03 PM-F01).</summary>
        internal BattleMeasurementSource MeasurementSource { get; set; }

        /// <summary>
        /// 실행 자격 (`RD-05` `RD05-X11`). null이면 확인하지 않는다. 실행 직전에 false면 실행하지 않고
        /// "취소된 행동" 진단 사건을 남긴다. 이미 적용된 피해·상태는 되돌리지 않는다.
        /// </summary>
        public System.Func<BattleContext, bool> ExecutionQualification { get; set; }

        /// <summary>실행 자격의 전장 개체 출처 (`RD05-X11`). 출처 사망으로 취소될 때 취소 진단의 원인 사건을 사망 확정으로 연결한다.</summary>
        internal RuntimeUnit QualificationSource { get; set; }

        /// <summary>실행 전 취소되면 Execute를 부르지 않는다 (Before 트리거의 무효화 등).</summary>
        public bool IsCancelled { get; private set; }

        public void Cancel()
        {
            IsCancelled = true;
        }

        public abstract void Execute(BattleContext context);

        public override string ToString()
        {
            return Type.ToString();
        }
    }
}
