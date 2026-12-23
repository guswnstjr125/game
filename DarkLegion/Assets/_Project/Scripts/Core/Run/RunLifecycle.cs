using System.Collections.Generic;
using System.Linq;

namespace DarkLegion.Core
{
    /// <summary>
    /// 런 객체의 생성과 포기 표시. 공식 경로와 레거시 <see cref="RunFlow"/>가 함께 쓰며, 이 클래스는 레거시 서비스를 부르지 않는다 (#246 완료 조건).
    /// 맵, 시작 유물, 콘텐츠 판본, 저장과 정산은 호출자가 맡는다.
    /// </summary>
    internal static class RunLifecycle
    {
        /// <summary>런 상태를 만들고 시작 카드와 유물을 등록한다. 해금 기록은 5층 런에서만 읽는다.</summary>
        internal static RunState Create(string runId, long rngSeed, string startClass, int maxHp, IEnumerable<string> startDeck, IEnumerable<string> startRelics,
            bool tutorialEnabled, RunMode mode, MetaSaveDTO unlocks)
        {
            ClassSelectionFlow.RequireMvpClass(startClass, nameof(startClass));
            var run = new RunState(mode) { RunId = runId, RngSeed = rngSeed, StartClass = startClass, MaxHp = maxHp, CurrentHp = maxHp, TutorialEnabled = tutorialEnabled };
            run.SyncMaxHpBaseline();
            run.EnsureIdRegistry();
            if (!run.Stage1Build)
            {
                run.RareCardsUnlocked = unlocks?.UnlockedCards?.Contains("UNL_CARD_RARE_T1") == true;
                run.LegendaryCardsUnlocked = unlocks?.UnlockedCards?.Contains("UNL_CARD_LEG") == true;
                run.UnlockedRelicsAtStart = unlocks?.UnlockedRelics == null ? new List<string>() : unlocks.UnlockedRelics.Distinct().OrderBy(id => id, System.StringComparer.Ordinal).ToList();
            }
            foreach (var id in startDeck) run.AddCard(id);
            RelicAcquisition.RegisterStartingRelics(run, startRelics);
            return run;
        }

        /// <summary>진행 중인 런만 포기로 끝낸다. 이미 끝난 결과는 바꾸지 않는다.</summary>
        internal static void Forfeit(RunState run)
        {
            if (run.Outcome == RunOutcome.InProgress) run.Outcome = RunOutcome.Forfeit;
        }
    }
}
