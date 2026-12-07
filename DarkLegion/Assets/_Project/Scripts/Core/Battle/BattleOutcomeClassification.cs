namespace DarkLegion.Core
{
    /// <summary>
    /// 전투 결과의 상위/시뮬레이터 전달 계약 (`RD-01` §6.3, IMP-006).
    /// 신규 시뮬레이터 기반(IMP-060)이 아니라, 비상 중단을 정상 패배와 분리하는 분류만 담당한다.
    /// </summary>
    public static class BattleOutcomeClassification
    {
        public const string SimulationError = "simulation_error";

        public static bool AllowsNormalSettlement(BattleOutcome outcome) =>
            outcome == BattleOutcome.Victory || outcome == BattleOutcome.Defeat;

        public static string ForSimulation(BattleOutcome outcome)
        {
            switch (outcome)
            {
                case BattleOutcome.Victory: return "Victory";
                case BattleOutcome.Defeat: return "Defeat";
                case BattleOutcome.EmergencyStopped: return SimulationError;
                default: return "InProgress";
            }
        }
    }
}
