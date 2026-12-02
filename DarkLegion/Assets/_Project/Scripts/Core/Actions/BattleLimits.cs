namespace DarkLegion.Core
{
    /// <summary>무한 루프 방지 한도 (`06` §9.5, `05` §4).</summary>
    public static class BattleLimits
    {
        public const int MaxQueueCount = 500;
        public const int MaxTriggerDepth = 32;
        public const int MaxTriggerIterationsPerFlush = 20;
        /// <summary>가장 바깥 Process 1회당 실행 시도(취소 포함) 상한. 1,001번째 시도에 비상 중단 (D-95, FIX-04).</summary>
        public const int MaxExecutePerProcess = 1000;
        /// <summary>노드당 30턴 초과 시 패배 (`03` §2).</summary>
        public const int MaxTurnCount = 30;
    }
}
