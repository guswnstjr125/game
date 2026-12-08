using System.Collections.Generic;
using System.Linq;

namespace DarkLegion.Core
{
    /// <summary>
    /// 한 턴 진행 (`06` §13.1): 플레이어 턴 시작(Crystal·드로우·의도 확정) → Main·Command → Resolve(방어 먼저, 공격 Front→Middle→Back) → Enemy Phase(확정된 행동) → 턴 종료.
    /// D-27 커맨드, D-28 의도, D-29 피격, D-02 소환 턴 행동.
    /// </summary>
    public static class TurnFlow
    {
        public const int DefendShieldBase = 3;

        public static void StartPlayerTurn(BattleContext ctx)
        {
            if (ctx.BlocksNormalInput) return;
            ctx.BeginTurn();
            ctx.Player.ResetCrystalForTurn();
            if (ctx.Turn == 1) ctx.Player.CurrentCrystal = ctx.StartingCrystal;
            RelicEffects.OnPlayerTurnStart(ctx);
            ctx.Player.Deck.Draw(RuntimeDeck.TurnStartDraw);
            ctx.Queue.Process(); // 드로우 시 저주 (D-75)
            if (ctx.Player.CurrentHP <= 0) // 피의 대가 HP 손실로 0이 되면 패배
            {
                ctx.EvaluateOutcome();
                return;
            }
            foreach (var a in ctx.Allies)
            {
                a.Command = UnitCommand.Attack;
                a.AttackTarget = null;
            }
            MonsterEffects.OnPlayerTurnStart(ctx);
            ctx.Intents.Clear();
            foreach (var e in ctx.Enemies.Where(e => !e.IsDead).ToList())
            {
                var actions = ctx.DecideIntent(e);
                if (actions != null && actions.Count > 0) ctx.Intents[e] = actions;
            }
        }

        public static BattleOutcome EndPlayerTurn(BattleContext ctx)
        {
            if (ctx.BlocksNormalInput) return ctx.Outcome;
            ctx.State = BattleState.Resolving;
            var order = Enumerable.Range(0, BattleField.AllySlotCount)
                .Select(i => ctx.Field.At(TeamType.Player, (SlotPosition)i) as RuntimeMonster)
                .Where(m => m != null && !m.IsDead).ToList();

            // 방어는 Resolve 시작에 먼저 (D-27)
            foreach (var m in order.Where(m => m.Command == UnitCommand.Defend && m.Statuses.CanAct))
            {
                m.Statuses.Apply(StatusType.Shield, DefendShieldBase + m.EffectiveDefense, ctx);
            }
            foreach (var m in order.Where(m => m.Command == UnitCommand.Attack))
            {
                var attackSequence = new AttackSequence();
                for (int i = 0; i <= m.ExtraActionsThisTurn; i++)
                {
                    if (m.IsDead || !m.Statuses.CanAct) break;
                    var target = m.AttackTarget != null && m.AttackTarget.IsTargetable ? m.AttackTarget : DefaultAllyTarget(ctx);
                    if (target == null) break;
                    MonsterEffects.Attack(ctx, m, target, attackSequence);
                    ctx.Queue.Process();
                }
            }
            if (ctx.EvaluateOutcome() != BattleOutcome.None) return ctx.Outcome;

            ctx.State = BattleState.EnemyPhase;
            foreach (var e in EnemyOrder(ctx))
            {
                if (e.IsDead) continue;
                e.BeginEnemyTurn();
                if (!ctx.Intents.TryGetValue(e, out var actions)) continue;
                if (!e.Statuses.CanAct)
                {
                    ctx.UndoIntent(e);
                    continue;
                }
                // 행동이 여럿이면 표 순서대로, 하나씩 처리한다 (보스 2회 공격은 매번 대상을 다시 고른다, `12` §6.3)
                foreach (var d in actions)
                {
                    if (e.IsDead) break;
                    EnemyAi.Execute(ctx, e, d);
                    ctx.Queue.Process();
                    if (ctx.EvaluateOutcome() != BattleOutcome.None) return ctx.Outcome;
                }
            }
            return ctx.EndTurn();
        }

        /// <summary>아군 공격의 기본 대상: Taunt 적, 없으면 적 앞줄, 없으면 독립 보스 (D-27, IMP-010).</summary>
        public static RuntimeEnemy DefaultAllyTarget(BattleContext ctx)
        {
            var taunt = ctx.Enemies.FirstOrDefault(e => e.IsTargetable && e.Statuses.Has(StatusType.Taunt));
            if (taunt != null) return taunt;
            if (ctx.Field.FrontLine(TeamType.Enemy) is RuntimeEnemy front) return front;
            var boss = ctx.Field.Boss;
            return boss != null && boss.IsTargetable ? boss : null;
        }

        /// <summary>
        /// 적 행동 순서: 독립 보스 본체 1회 + 일반 슬롯 Front→Extra1.
        /// 보스를 슬롯과 Enemies에서 두 번 순회하지 않는다 (SAFE-010-04).
        /// </summary>
        private static List<RuntimeEnemy> EnemyOrder(BattleContext ctx)
        {
            var list = new List<RuntimeEnemy>();
            if (ctx.Field.Boss != null) list.Add(ctx.Field.Boss);
            for (int i = 0; i < BattleField.EnemySlotCount; i++)
            {
                if (ctx.Field.At(TeamType.Enemy, (SlotPosition)i) is RuntimeEnemy e
                    && !ReferenceEquals(e, ctx.Field.Boss))
                    list.Add(e);
            }
            return list;
        }
    }
}
