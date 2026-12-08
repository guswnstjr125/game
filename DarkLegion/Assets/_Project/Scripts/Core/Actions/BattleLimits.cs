namespace DarkLegion.Core
{
    /// <summary>무한 루프 방지 한도 (`06` §9.5, `05` §4).</summary>
    public static class BattleLimits
    {
        public const int MaxQueueCount = 500;
        public const int MaxTriggerDepth = 32;
        public const int MaxTriggerIterationsPerFlush = 20;
        /// <summary>가장 바깥 Process 1회당 실행 시도 상한 (`RD-01` §6.1, `RD05-B05`). 1,001번째 시도에서 비상 중단. 취소된 시도도 센다.</summary>
        public const int MaxExecutePerProcess = 1000;
        /// <summary>
        /// 시뮬레이터·측정용 루프 가드만. 제품 전투의 패배·승리·중단 조건이 아니다 (`RP-06` F26, `RD05-L01`, IMP-011).
        /// </summary>
        public const int MeasurementTurnGuard = 1000;
        /// <summary>레거시 별칭. 값은 측정 가드이며 30턴 강제 패배는 제거됐다.</summary>
        public const int MaxTurnCount = MeasurementTurnGuard;
    }
}
