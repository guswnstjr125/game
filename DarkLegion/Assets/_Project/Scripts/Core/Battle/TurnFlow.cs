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
            if (ctx.Turn == 1)
            {
                ctx.ApplyBattleStartPersistentEffects();
                ctx.ApplyFirstTurnCrystalNodeBuffs();
            }
            ctx.ExecuteEchoReservations();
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
            // IMP-090: 공식 몬스터 특성 PlayerTurnStart (등장 순서, 배열 순서).
            OfficialMonsterTraitRuntime.OnPlayerTurnStart(ctx);
            // 등장 라운드 < r 인 적만, 등장 순서대로 예고 (RD05-R11, RD06-O02·O03)
            ctx.FixIntents();
        }

        /// <param name="legacyBatch">레거시 방어·일괄 공격을 먼저 실행할지. 공식 화면의 턴 종료는 false다 (DC-BTL-03).</param>
        public static BattleOutcome EndPlayerTurn(BattleContext ctx, bool legacyBatch = true)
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
            if (legacyBatch && ResolveLegacyBatch(ctx) != BattleOutcome.None) return ctx.Outcome;
            return FinishRound(ctx);
        }

        static BattleOutcome ResolveLegacyBatch(BattleContext ctx)
        {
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
            return ctx.EvaluateOutcome();
        }

        static BattleOutcome FinishRound(BattleContext ctx)
        {
            // 단계 6: 플레이어 턴 종료 (손패) — 라운드 종료와 분리 (TURN-011-05, SAFE-011-09)
            ctx.RunSystemPhase("PlayerTurnEnd", c =>
            {
                if (c.IsBattleEnded) return;
                c.EndPlayerPhase();
            });
            if (ctx.IsBattleEnded) return ctx.Outcome;

            // 단계 7: 적 턴 시작 — 행동 목록 고정 (TURN-011-02)
            List<(RuntimeEnemy enemy, List<BattleContext.IntentEntry> actions)> plan = null;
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
                if (enemy.IsDead) { MarkActorDied(actions); continue; }
                bool anyUnblocked = false;
                for (int i = 0; i < actions.Count; i++)
                {
                    var entry = actions[i];
                    bool last = i == actions.Count - 1;
                    if (ctx.IsBattleEnded) return ctx.Outcome;
                    if (enemy.IsDead) { MarkActorDied(actions); break; }
                    ctx.RunSystemPhase("EnemyAction", c =>
                    {
                        if (c.IsBattleEnded || enemy.IsDead) return;
                        if (!ResolveAndExecute(c, enemy, entry))
                        {
                            // 모든 행동이 차단된 경우에만 마지막 행동에서 패턴을 1회 되돌린다 (대상 없음·소환 0은 차단이 아니다).
                            if (last && !anyUnblocked) c.UndoIntent(enemy);
                            return;
                        }
                        anyUnblocked = true;
                    });
                    if (enemy.IsDead && i < actions.Count - 1) { MarkActorDied(actions); break; }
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
        private static List<(RuntimeEnemy enemy, List<BattleContext.IntentEntry> actions)> BuildEnemyActionPlan(BattleContext ctx)
        {
            var plan = new List<(RuntimeEnemy enemy, List<BattleContext.IntentEntry> actions)>();
            // 등장 순서 (RD06-O02). 예고가 만들어 둔 목록을 그대로 고정한다 (RD06-O04).
            foreach (var e in ctx.Enemies.OrderBy(x => x.EntityId?.Sequence ?? int.MaxValue).ToList())
            {
                if (e.IsDead) continue;
                if (e.SpawnRound >= ctx.Turn) continue;
                e.BeginEnemyTurn();
                var steps = ctx.IntentEntries.Where(x => x.Enemy == e && x.Intent.State == IntentState.Pending).ToList();
                if (steps.Count == 0) continue;
                plan.Add((e, steps));
            }
            return plan;
        }

        private static void MarkActorDied(List<BattleContext.IntentEntry> actions)
        {
            foreach (var x in actions) if (x.Status == IntentExecutionStatus.Pending) x.Status = IntentExecutionStatus.ActorDied;
        }

        /// <summary>
        /// 실행 직전 재검증과 실행 (`RD06-§10`, `RD-10` A01·A02). 차단이면 false, 그 밖(실행·대상 없음)은 true.
        /// 예고 대상이 유효하면 그대로(난수 없음), 무효면 같은 규칙으로 재선택한다. 결과는 예고 ID와 함께 사건·상태로 남긴다.
        /// </summary>
        private static bool ResolveAndExecute(BattleContext c, RuntimeEnemy enemy, BattleContext.IntentEntry entry)
        {
            var d = entry.Def;
            var intent = entry.Intent;
            string id = intent.IntentId.ToString();
            var actor = enemy.EntityId ?? default(BattleEntityId);
            if (!enemy.Statuses.CanUseAbility || (EnemyAi.IsDirectAttackDef(d) && !enemy.Statuses.CanDirectAttack))
            {
                entry.Status = IntentExecutionStatus.Blocked;
                c.Events.RecordEnemyActionEvent(actor, id, intent.TargetId, "Blocked", "EnemyActionBlocked");
                return false;
            }
            RuntimeUnit target = null;
            bool changed = false;
            string reason = null;
            if (EnemyAi.HasSingleTarget(d))
            {
                var r = EnemyAi.ResolveTarget(c, enemy, d, intent.TargetId);
                if (r.target == null)
                {
                    entry.Status = IntentExecutionStatus.NoTarget;
                    c.Events.RecordEnemyActionEvent(actor, id, null, "NoTarget", "EnemyActionNoTarget");
                    return true;
                }
                target = r.target; changed = r.changed; reason = r.reason;
            }
            var ev = c.Events.RecordEnemyActionEvent(actor, id, target?.EntityId, changed ? "ExecutedAfterRetarget" : "Executed", "EnemyAction");
            if (changed)
            {
                c.Events.RecordEvent(BattleEventStage.Derived, BattleEventKind.EnemyTargetChanged, BattleEventSource.EnemyAction, ev.Sequence,
                    actorEntityId: actor, targetEntityId: target.EntityId,
                    detailCode: $"{id}:{(intent.TargetId.HasValue ? intent.TargetId.Value.Sequence.ToString() : "none")}->{target.EntityId?.Sequence}",
                    intentId: id, resolutionReason: reason);
            }
            entry.Status = changed ? IntentExecutionStatus.ExecutedAfterRetarget : IntentExecutionStatus.Executed;
            // 실행 결과 사건은 이 행동 사건(예고 ID)을 원인으로 잇는다 (RD06-M04).
            c.Events.PushCause(ev.Sequence);
            try
            {
                c.Traps.OpenDeclarationWindow(enemy, d, target, intent.Scope);
                if (enemy.IsDead || c.Queue.EmergencyStopped)
                {
                    // 함정이 행동한 적을 쓰러뜨렸다: 선언한 행동의 효과를 실행하지 않는다 (상세 설계 §6.3.2 1-3, RD05-X11).
                    if (enemy.IsDead) entry.Status = IntentExecutionStatus.ActorDied;
                    c.RecordDiagnostic($"Cancelled:EnemyAction:{d.ActionId}", enemy);
                }
                else if (c.OfficialCombat == null)
                    EnemyAi.Execute(c, enemy, d, target, intent.Scope);
                else
                    c.OfficialCombat.Execute(c, enemy, d, target, intent, ev.Sequence);
                c.Queue.Process();
            }
            finally { c.Events.PopCause(ev.Sequence); }
            c.EvaluateOutcome();
            return true;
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
    }
}
