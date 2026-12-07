namespace DarkLegion.Core
{
    /// <summary>
    /// 비상 중단 후 저장·튜토리얼 정합의 최소 가드 (`RD-01` §6.3, `RD-19`, IMP-006 FIX-006).
    /// 신규 복구 UX가 아니라, 정상 정산·저장 덮어쓰기를 막는 결정만 담는다.
    /// </summary>
    public static class BattleOutcomePersistence
    {
        /// <summary>정상 승/패만 BattleEntry를 보상·정산 저장으로 교체한다. 비상 중단은 덮어쓰지 않는다.</summary>
        public static bool ShouldOverwriteBattleEntryCheckpoint(BattleOutcome outcome) =>
            BattleOutcomeClassification.AllowsNormalSettlement(outcome);

        /// <summary>비상 중단에서는 안내 전투 완료 메타 정합을 돌리지 않는다.</summary>
        public static bool ShouldReconcileTutorialAfterBattle(BattleOutcome outcome) =>
            BattleOutcomeClassification.AllowsNormalSettlement(outcome);

        /// <summary>비상 중단에서는 맵 Resume·BattleEntry 재진입 등 자동 복구를 하지 않는다.</summary>
        public static bool ShouldAutoResumeAfterBattle(BattleOutcome outcome) =>
            outcome == BattleOutcome.Defeat;

        /// <summary>비상 중단에서는 결과 버튼으로 정상 보상/패배 흐름에 들어가지 않는다.</summary>
        public static bool ShouldOfferBattleResultNavigation(BattleOutcome outcome) =>
            BattleOutcomeClassification.AllowsNormalSettlement(outcome);
    }
}
