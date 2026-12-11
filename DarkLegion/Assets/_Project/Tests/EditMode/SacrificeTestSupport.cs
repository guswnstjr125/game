using DarkLegion.Core;
using NUnit.Framework;

namespace DarkLegion.Tests.EditMode
{
    /// <summary>
    /// 희생 테스트 도우미 (IMP-024A). 직접 희생 API는 RD08-S01로 제거되었으므로 희생은
    /// 카드 사용 JU(피의 의식) 또는 트리거·시스템 효과의 희생 Main(RD08-S11)으로만 일으킨다.
    /// </summary>
    public static class SacrificeTestSupport
    {
        private static int _nextInstanceId = 90000;

        /// <summary>
        /// 트리거·시스템 효과의 희생 (RD08-S11·RD08-P02 ②·③). 플레이어 입력이 아니다.
        /// JU 안이면 희생 Main만 등록하고, 밖이면 시스템 JU 하나로 처리까지 끝낸다.
        /// </summary>
        public static void SacrificeByEffect(BattleContext ctx, RuntimeMonster target)
        {
            if (ctx.Events.HasActiveJu)
            {
                ctx.Queue.EnqueueMain(new SacrificeAction { Target = target });
                return;
            }
            ctx.ExecuteJudgment(new JudgmentInputRecord("EffectSacrifice", target?.EntityId),
                c => c.Queue.EnqueueMain(new SacrificeAction { Target = target }), JudgmentInputKind.System);
        }

        /// <summary>
        /// 피의 의식(NEC_ACT_001, 희생 [1, 1] + Crystal 보너스)으로 희생한다. 비용만큼 Crystal을 더해 두고 쓴다.
        /// 카드 정의가 없으면 StageOneCards를 쓴다.
        /// </summary>
        public static PlayResult SacrificeByBloodRite(BattleContext ctx, RuntimeMonster target, bool upgraded = false, bool topUpCrystal = true)
        {
            if (ctx.Cards == null || ctx.Cards.Get("NEC_ACT_001") == null) ctx.Cards = StageOneCards.Create();
            var card = ctx.Cards.Get("NEC_ACT_001").CreateCard(++_nextInstanceId, upgraded);
            Assert.IsTrue(ctx.Player.Deck.AddToHand(card), "피의 의식을 손패에 넣지 못했다");
            if (topUpCrystal) ctx.Player.CurrentCrystal += card.Cost;
            return ctx.PlayCard(card, target);
        }
    }
}
