using System.Collections.Generic;
using System.Linq;
using DarkLegion.Core;

namespace DarkLegion.Sim
{
    /// <summary>
    /// 시뮬용 탐욕 플레이어. 사람이 할 법한 단순한 선택만 한다 (최적이 아니다):
    /// 0비용 카드 → 파편 소환 → 비싼 몬스터부터 앞 칸에 → 파편·빈사 아군 희생(Crystal이 모자라거나 칸이 막혔을 때) → 부패의 손길.
    /// 커맨드는 전부 공격(기본값). 융합은 하지 않는다 (시작 덱에 FUS_001·014 재료 쌍이 한 장씩뿐).
    /// 기본 행동 상한 40은 기존 루프와 같다. 더 낮은 상한은 호출자가 넘긴다.
    /// </summary>
    public sealed class SimBot
    {
        public const int DefaultActionCap = 40;
        private const string Shard = "NEU_MON_001";
        /// <summary>이번 턴에 시도한 카드와 결과 (추적용).</summary>
        public readonly List<string> Actions = new List<string>();
        /// <summary>이번 호출이 행동 상한까지 채우고 전투가 끝나지 않았으면 true.</summary>
        public bool HitActionLimit { get; private set; }

        private bool Log(string what, PlayResult r)
        {
            Actions.Add(what + ":" + r);
            return r == PlayResult.Ok;
        }

        public void PlayMainPhase(BattleContext ctx, int maxActions = DefaultActionCap)
        {
            HitActionLimit = false;
            int actions = 0;
            for (; actions < maxActions && ctx.Outcome == BattleOutcome.None; actions++)
            {
                if (!TryAct(ctx)) break;
                ctx.Queue.Process();
                while (ctx.State == BattleState.WaitingDiscard) ctx.ResolveDiscard(DiscardChoice(ctx));
            }
            if (actions >= maxActions && ctx.Outcome == BattleOutcome.None)
            {
                HitActionLimit = true;
                return;
            }
            // LG-02: 카드 행동 종료 후 공식 개별 공격(TryAttack)으로 공격 가능 아군이 슬롯 순 공격
            var order = Enumerable.Range(0, BattleField.AllySlotCount)
                .Select(i => ctx.Field.At(TeamType.Player, (SlotPosition)i) as RuntimeMonster)
                .Where(m => m != null && !m.IsDead).ToList();
            foreach (var ally in order)
            {
                while (ctx.Outcome == BattleOutcome.None && ally.CanBasicAttack(ctx.Turn) && ally.RemainingAttacks > 0 && !ally.IsDead && ally.Statuses.CanDirectAttack)
                {
                    var target = TurnFlow.DefaultAllyTarget(ctx);
                    if (target == null || !ctx.TryAttack(ally, target).Accepted) break;
                }
            }
        }

        private static CardDefinition Def(BattleContext c, RuntimeCard card) => c.Cards.Get(card.CardId);

        private static bool Affordable(BattleContext c, RuntimeCard card) => c.Player.CurrentCrystal >= card.Cost;

        private static SlotPosition? FreeSlot(BattleContext c)
        {
            foreach (var p in new[] { SlotPosition.Front, SlotPosition.Middle, SlotPosition.Back })
            {
                if (c.Field.At(TeamType.Player, p) == null) return p;
            }
            return null;
        }

        private static List<RuntimeCard> Hand(BattleContext c) => c.Player.Deck.Hand.ToList();

        private static RuntimeEnemy HighestHpEnemy(BattleContext c) =>
            c.Enemies.Where(e => e.IsTargetable).OrderByDescending(e => e.CurrentHP).FirstOrDefault();

        /// <summary>희생해도 아까운 게 적은 아군: 파편, 그다음 HP 3 이하인 Lv1. Soulbound는 안 된다.</summary>
        private static RuntimeMonster Fodder(BattleContext c) =>
            c.Allies.Where(a => !a.IsDead && !a.IsSoulbound && (a.DataId == Shard || (a.Level == 1 && a.CurrentHP <= 3)))
                .OrderBy(a => a.DataId == Shard ? 0 : 1).ThenBy(a => a.CurrentHP).FirstOrDefault();

        /// <summary>손패에 Crystal이 모자라 못 내는 카드가 있다 (몬스터는 빈 칸이 있을 때만).</summary>
        private static bool WantsCrystal(BattleContext c, bool freeSlotAfter) =>
            Hand(c).Any(card => !Affordable(c, card) && (Def(c, card).Type != CardType.Monster || freeSlotAfter));

        private bool TryAct(BattleContext c)
        {
            var hand = Hand(c);

            // 1) 기회 포착 (0)
            var opp = hand.FirstOrDefault(x => x.CardId == "NEU_ACT_001");
            if (opp != null && Log("opp", c.PlayCard(opp, null))) return true;

            // 2) 영혼 추출 (0): 희생할 아군에게 (없으면 HP가 가장 낮은 아군)
            var soul = hand.FirstOrDefault(x => x.CardId == "NEC_SKL_001" && Affordable(c, x));
            var soulTarget = Fodder(c) ?? c.Allies.Where(a => !a.IsDead).OrderBy(a => a.CurrentHP).FirstOrDefault();
            if (soul != null && soulTarget != null && c.PlayCard(soul, soulTarget) == PlayResult.Ok) return true;

            // 3) 파편 소환 (0): Back부터
            var shard = hand.FirstOrDefault(x => x.CardId == Shard);
            if (shard != null)
            {
                var pos = new[] { SlotPosition.Back, SlotPosition.Middle, SlotPosition.Front }.Cast<SlotPosition?>().FirstOrDefault(p => c.Field.At(TeamType.Player, p.Value) == null);
                if (pos.HasValue && c.PlayCard(shard, null, pos) == PlayResult.Ok) return true;
            }

            // 4) 비싼 몬스터부터 앞 칸에
            var slot = FreeSlot(c);
            if (slot.HasValue)
            {
                var mon = hand.Where(x => Def(c, x).Type == CardType.Monster && x.CardId != Shard && Affordable(c, x)).OrderByDescending(x => x.Cost).ThenByDescending(x => Def(c, x).Hp).FirstOrDefault();
                if (mon != null && c.PlayCard(mon, null, slot) == PlayResult.Ok) return true;
            }

            // 5) 희생: Crystal이 모자라거나, 칸이 다 차서 손패 몬스터를 못 낼 때. 피의 의식(+1 보너스)만 쓴다.
            //    직접 희생 명령은 없다 (RD08-S01, IMP-024A)
            var fodder = Fodder(c);
            bool blockedMonster = !slot.HasValue && hand.Any(x => Def(c, x).Type == CardType.Monster && x.CardId != Shard);
            if (fodder != null && (WantsCrystal(c, true) || blockedMonster))
            {
                var rite = hand.FirstOrDefault(x => x.CardId == "NEC_ACT_001" && Affordable(c, x));
                if (rite != null && c.PlayCard(rite, fodder) == PlayResult.Ok) return true;
            }

            // 6) 부패의 손길: HP가 가장 많은 적
            var decay = hand.FirstOrDefault(x => x.CardId == "NEC_SKL_003" && Affordable(c, x));
            var target = HighestHpEnemy(c);
            if (decay != null && target != null && Log("decay", c.PlayCard(decay, target))) return true;

            return false;
        }

        /// <summary>
        /// 버릴 카드: 이번 턴 못 쓰는 카드부터 — 칸이 없는 몬스터, 희생할 아군이 없는 피의 의식, Crystal이 모자란 가장 비싼 카드.
        /// 다 쓸 수 있으면 가장 싼 몬스터 (몬스터는 다음 턴에도 쓸 수 있고, 부패의 손길·영혼 추출은 이번 턴 가치가 크다).
        /// </summary>
        private static RuntimeCard DiscardChoice(BattleContext c)
        {
            var hand = Hand(c);
            bool slot = FreeSlot(c).HasValue;
            return hand.FirstOrDefault(x => Def(c, x).Type == CardType.Monster && x.CardId != Shard && !slot)
                ?? hand.FirstOrDefault(x => x.CardId == "NEC_ACT_001" && Fodder(c) == null)
                ?? hand.Where(x => !Affordable(c, x)).OrderByDescending(x => x.Cost).FirstOrDefault()
                ?? hand.Where(x => Def(c, x).Type == CardType.Monster).OrderBy(x => x.Cost).FirstOrDefault()
                ?? hand.OrderByDescending(x => x.Cost).First();
        }
    }
}
