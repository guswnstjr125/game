using System.Collections.Generic;
using System.Linq;

namespace DarkLegion.Core
{
    /// <summary>
    /// 라운드 진행 (`RD-05` §3): 플레이어 턴 시작 → 행동 → 플레이어 턴 종료 → 적 턴 → 라운드 종료.
    /// 레거시 커맨드 Resolve는 IMP-012 개별 공격 JU로 이전하기 전까지 호환 경로로 유지한다.
    /// </summary>
    public static class TurnFlow
    {
        public const int DefendShieldBase = 3;

        public static void StartPlayerTurn(BattleContext ctx)
        {
            if (ctx.CanStartPlayerTurn()) ApplyPlayerTurnStart(ctx);
        }

        internal static void ApplyPlayerTurnStart(BattleContext ctx)
        {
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
            // 등장 라운드 < r 인 적만 예고 (RD05-R11)
            foreach (var e in ctx.Enemies.Where(e => !e.IsDead && e.SpawnRound < ctx.Turn).ToList())
            {
                var actions = ctx.DecideIntent(e);
                if (actions != null && actions.Count > 0) ctx.Intents[e] = actions;
            }
        }

        public static BattleOutcome EndPlayerTurn(BattleContext ctx)
        {
            // AwaitChoice·전투 종료·비상 중단·중간 선택·비 PlayerPhase: 무효 (RD05-R04, SAFE-011-02·03·04)
            if (ctx.BlocksNormalInput || ctx.IsBattleEnded || ctx.IsSessionClosed) return ctx.Outcome;
            if (ctx.ActiveChoice != null
                || ctx.State == BattleState.WaitingDiscard
                || ctx.State == BattleState.WaitingReplace) return ctx.Outcome;
            // PlayerPhase·CommandPhase는 플레이어 행동 가능 구간의 일부 (RD05-R04, 레거시 Command Phase)
            if (ctx.State != BattleState.PlayerPhase && ctx.State != BattleState.CommandPhase)
                return ctx.Outcome;

            // 레거시 Resolve: 명시 방어만. 미공격 자동 방어 없음 (F23, RD05-R05).
            ctx.State = BattleState.Resolving;
            var order = Enumerable.Range(0, BattleField.AllySlotCount)
                .Select(i => ctx.Field.At(TeamType.Player, (SlotPosition)i) as RuntimeMonster)
                .Where(m => m != null && !m.IsDead).ToList();

            // 임시 호환 정책 (FIX-012-02, 최종 설계 아님): 이번 턴에 개별 공격을 한 몬스터는 방어 보호막을 받지 않는다.
            // 방어 명령 몬스터는 아래 일괄 공격에서 빠지므로 이 시점의 소비 횟수는 개별 공격뿐이다.
            foreach (var m in order.Where(m => m.Command == UnitCommand.Defend && m.Statuses.CanUseAbility && m.AttacksConsumedThisTurn == 0))
            {
                m.Statuses.Apply(StatusType.Shield, DefendShieldBase + m.EffectiveDefense, ctx);
            }
            foreach (var m in order.Where(m => m.Command == UnitCommand.Attack))
            {
                // 소환 턴 자격 없으면 남은 횟수(X)가 있어도 공격하지 않는다 (T5-07, RD05-N01).
                if (!m.CanBasicAttack(ctx.Turn)) continue;
                var attackSequence = new AttackSequence();
                while (m.RemainingAttacks > 0)
                {
                    if (m.IsDead || !m.Statuses.CanDirectAttack) break;
                    // FIX-011-03: 유효 대상 확정 후에만 U 소비. 대상 없으면 U 불변.
                    var target = ctx.BatchAttackTarget(m);
                    if (target == null) break;
                    if (!ctx.ResolveAttack(m, target, attackSequence)) break;
                    if (ctx.EvaluateOutcome() != BattleOutcome.None) return ctx.Outcome;
                }
            }
            if (ctx.EvaluateOutcome() != BattleOutcome.None) return ctx.Outcome;

            // 단계 6: 플레이어 턴 종료 (손패) — 라운드 종료와 분리 (TURN-011-05, SAFE-011-09)
            ctx.RunSystemPhase("PlayerTurnEnd", c =>
            {
                if (c.IsBattleEnded) return;
                c.EndPlayerPhase();
            });
            if (ctx.IsBattleEnded) return ctx.Outcome;

            // 단계 7: 적 턴 시작 — 행동 목록 고정 (TURN-011-02)
            List<(RuntimeEnemy enemy, List<EnemyActionDef> actions)> plan = null;
            ctx.RunSystemPhase("EnemyTurnStart", c =>
            {
                if (c.IsBattleEnded) return;
                c.State = BattleState.EnemyPhase;
                plan = BuildEnemyActionPlan(c);
            });
            if (ctx.IsBattleEnded) return ctx.Outcome;
            if (plan == null) plan = BuildEnemyActionPlan(ctx);

            // 단계 8: 적 행동 1건 = 시스템 JU 1건 (RD05-R01). 전투 종료 시 나머지 금지 (SAFE-011-11)
            foreach (var step in plan)
            {
                if (ctx.IsBattleEnded) return ctx.Outcome;
                var enemy = step.enemy;
                var actions = step.actions;
                if (enemy.IsDead) continue;
                bool anyUnblocked = false;
                for (int i = 0; i < actions.Count; i++)
                {
                    var d = actions[i];
                    bool last = i == actions.Count - 1;
                    if (ctx.IsBattleEnded) return ctx.Outcome;
                    if (enemy.IsDead) break;
                    ctx.RunSystemPhase("EnemyAction", c =>
                    {
                        if (c.IsBattleEnded || enemy.IsDead) return;
                        // 실행 직전 재검증: Stun은 전체, Bind는 직접 공격만 (`RD-10` A01·A02).
                        if (!enemy.Statuses.CanUseAbility || (d.ActionType == "Attack" && !enemy.Statuses.CanDirectAttack))
                        {
                            // 모든 행동이 차단된 경우에만 마지막 행동에서 패턴을 1회 되돌린다.
                            if (last && !anyUnblocked) c.UndoIntent(enemy);
                            return;
                        }
                        anyUnblocked = true;
                        EnemyAi.Execute(c, enemy, d);
                        c.Queue.Process();
                        c.EvaluateOutcome();
                    });
                }
            }
            if (ctx.IsBattleEnded) return ctx.Outcome;

            // 단계 9: 라운드 종료 (틱·Shield 만료)
            ctx.RunSystemPhase("RoundEnd", c =>
            {
                if (c.IsBattleEnded) return;
                c.EndRound();
            });
            return ctx.Outcome;
        }

        /// <summary>적 턴 시작에 행동 목록을 고정한다. 등장 라운드 = 현재 라운드인 적은 제외 (RD05-R09).</summary>
        private static List<(RuntimeEnemy enemy, List<EnemyActionDef> actions)> BuildEnemyActionPlan(BattleContext ctx)
        {
            var plan = new List<(RuntimeEnemy enemy, List<EnemyActionDef> actions)>();
            foreach (var e in EnemyOrder(ctx))
            {
                if (e.IsDead) continue;
                if (e.SpawnRound >= ctx.Turn) continue;
                e.BeginEnemyTurn();
                if (!ctx.Intents.TryGetValue(e, out var actions) || actions == null || actions.Count == 0)
                    continue;
                plan.Add((e, actions.ToList()));
            }
            return plan;
        }

        /// <summary>아군 공격의 기본 대상: Taunt 적, 없으면 적 앞줄, 없으면 독립 보스 (D-27, IMP-010).</summary>
        public static RuntimeEnemy DefaultAllyTarget(BattleContext ctx)
        {
            var taunt = ctx.Enemies.FirstOrDefault(e => e.Statuses.Has(StatusType.Taunt)
                && ctx.IsValidLiveUnit(e, requireTargetable: true));
            if (taunt != null) return taunt;
            for (int i = 0; i < BattleField.EnemySlotCount; i++)
            {
                var enemy = ctx.Field.At(TeamType.Enemy, (SlotPosition)i) as RuntimeEnemy;
                if (ctx.IsValidLiveUnit(enemy, requireTargetable: true)) return enemy;
            }
            var boss = ctx.Field.Boss;
            return ctx.IsValidLiveUnit(boss, requireTargetable: true) ? boss : null;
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
