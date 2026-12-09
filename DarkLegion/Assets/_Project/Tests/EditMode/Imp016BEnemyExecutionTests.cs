using System.Collections.Generic;
using System.Linq;
using DarkLegion.Core;
using NUnit.Framework;

namespace DarkLegion.Tests.EditMode
{
    /// <summary>
    /// IMP-016B: 예고 행동 실행·재검증·재선택·차단·상태·사건 연결 (RD-06 §10·§11·§13, T6-05~33 실행 계약).
    /// </summary>
    [Category("Stage1")]
    public class Imp016BEnemyExecutionTests
    {
        private int _id;
        private RecordingBattleEventSink _sink;

        private BattleContext NewContext(int seed = 6001)
        {
            var ctx = new BattleContext(seed) { DataVersion = "RD18-V1.0", Cards = StageOneCards.Create() };
            ctx.Player = new RuntimePlayer("P", 80, new RuntimeDeck(new RuntimeCard[0], ctx.Random));
            ctx.EnemyKits = new EnemyKitCatalog();
            _sink = new RecordingBattleEventSink();
            ctx.EventSink = _sink;
            return ctx;
        }

        private RuntimeMonster Ally(BattleContext ctx, SlotPosition pos, int hp = 60, int atk = 3, bool taunt = false)
        {
            var m = new RuntimeMonster("A" + (++_id), "NEC_MON_001", hp, atk, 0, null, false);
            Assert.AreEqual(SummonResult.Placed, ctx.Field.TrySummonAlly(m, pos, ctx));
            ctx.Queue.Process();
            if (taunt) m.Statuses.Apply(StatusType.Taunt, 1, ctx);
            return m;
        }

        private RuntimeEnemy Enemy(BattleContext ctx, string kit, SlotPosition pos, int hp = 80, params EnemyActionDef[] defs)
        {
            var kits = (EnemyKitCatalog)ctx.EnemyKits;
            if (defs.Length > 0) kits.Add(kit, defs);
            var e = new RuntimeEnemy("E" + (++_id), kit, hp, 10, 0, false);
            Assert.IsTrue(ctx.Field.PlaceEnemy(e, pos, ctx));
            return e;
        }

        private static EnemyActionDef Atk(string rule = null, string id = "HIT") =>
            new EnemyActionDef { ActionId = id, ActionType = "Attack", Value = 1, Target = rule };

        private RuntimeEnemy Boss(BattleContext ctx, params BossStep[] steps)
        {
            ctx.BossPatterns = new BossPatternCatalog();
            ctx.BossPatterns.Add("BOSS_T", steps);
            var b = new RuntimeEnemy("B" + (++_id), "BOSS_T", 200, 10, 0, true);
            Assert.IsTrue(ctx.Field.PlaceBoss(b, ctx));
            return b;
        }

        private static void Rest(params RuntimeMonster[] allies) { foreach (var a in allies) a.AttacksConsumedThisTurn = 1; }

        private IEnumerable<BattleEventRecord> Events() => _sink.SnapshotBatches().SelectMany(b => b.Events);
        private List<BattleEventRecord> Resolved() => Events().Where(e => e.Kind == BattleEventKind.EnemyActionResolved).ToList();

        private static void Kill(BattleContext ctx, RuntimeEnemy by, RuntimeUnit target) =>
            ctx.ExecuteJudgment(new JudgmentInputRecord("Test"), c =>
            {
                c.Queue.EnqueueMain(new DamageAction { Source = by, Target = target, BaseDamage = 9999, IsStatusTick = true, IgnoreShield = true });
                c.Queue.Process();
            });

        private BattleContext Started(int seed, out RuntimeMonster a, out RuntimeMonster b, out RuntimeEnemy e, params EnemyActionDef[] defs)
        {
            var ctx = NewContext(seed);
            a = Ally(ctx, SlotPosition.Front);
            b = Ally(ctx, SlotPosition.Middle);
            e = Enemy(ctx, "K" + seed, SlotPosition.Front, 80, defs);
            ctx.StartPlayerTurn();
            Rest(a, b);
            return ctx;
        }

        // ---------- 예고 대상 실행 (T6-05·06·07) ----------

        [Test]
        public void T6_05_MonsterFirst_ExecutesAgainstPlannedFirstAlly()
        {
            var ctx = Started(1, out var a, out var b, out var e, Atk());
            var intent = ctx.IntentList.Single();
            ctx.EndPlayerTurn();
            Assert.AreEqual(50, a.CurrentHP);
            Assert.AreEqual(60, b.CurrentHP);
            Assert.AreEqual(80, ctx.Player.CurrentHP);
            Assert.AreEqual(IntentExecutionStatus.Executed, ctx.IntentStatusOf(intent.IntentId));
        }

        [Test]
        public void T6_06_PlayerDirect_HitsPlayer_NoCounter()
        {
            var ctx = Started(2, out var a, out var b, out var e, Atk("PlayerDirect"));
            ctx.EndPlayerTurn();
            Assert.AreEqual(70, ctx.Player.CurrentHP);
            Assert.AreEqual(60, a.CurrentHP);
            Assert.AreEqual(80, e.CurrentHP, "플레이어 직접 공격에는 아군 반격이 없다");
        }

        [Test]
        public void T6_07_TauntAlly_IsPlanned_AndHit()
        {
            var ctx = NewContext(3);
            var a = Ally(ctx, SlotPosition.Front);
            var t = Ally(ctx, SlotPosition.Middle, taunt: true);
            Enemy(ctx, "K3", SlotPosition.Front, 80, Atk("PlayerDirect"));
            ctx.StartPlayerTurn(); Rest(a, t);
            ctx.EndPlayerTurn();
            Assert.AreEqual(50, t.CurrentHP);
            Assert.AreEqual(60, a.CurrentHP);
            Assert.AreEqual(80, ctx.Player.CurrentHP);
        }

        [Test]
        public void T6_16_ActionOrder_FollowsAppearanceOrder_BossFirst()
        {
            var ctx = NewContext(4);
            var a = Ally(ctx, SlotPosition.Front);
            var boss = Boss(ctx, new BossStep(1, 0, "Attack", 1, null, "FrontLine", false));
            var m1 = Enemy(ctx, "K4a", SlotPosition.Front, 80, Atk());
            var m2 = Enemy(ctx, "K4b", SlotPosition.Middle, 80, Atk());
            ctx.StartPlayerTurn(); Rest(a);
            ctx.EndPlayerTurn();
            var actors = Resolved().Select(r => r.ActorEntityId.Value.Sequence).ToList();
            CollectionAssert.AreEqual(new[] { boss.EntityId.Value.Sequence, m1.EntityId.Value.Sequence, m2.EntityId.Value.Sequence }, actors);
        }

        // ---------- 유효 대상 유지 (RD06-M01) ----------

        [Test]
        public void ValidPlannedTarget_IsKept_WithoutExtraRandom_OrTargetChangeEvent()
        {
            long Delta(string rule, out BattleContext used)
            {
                var ctx = Started(5, out _, out _, out _, Atk(rule));
                long before = ctx.Random.ConsumedCount;
                ctx.EndPlayerTurn();
                used = ctx;
                return ctx.Random.ConsumedCount - before;
            }
            long random = Delta("Random", out var c1);
            long plain = Delta(null, out _);
            Assert.AreEqual(plain, random, "예고 때 이미 뽑은 난수 외에 실행 때 추가 소비 없음");
            Assert.IsFalse(Events().Any(e => e.Kind == BattleEventKind.EnemyTargetChanged));
        }

        [Test]
        public void LateNonTauntAlly_DoesNotChangePlannedPlayerTarget_NoCounter()
        {
            var ctx = NewContext(6);
            var e = Enemy(ctx, "K6", SlotPosition.Front, 80, Atk());
            ctx.StartPlayerTurn();
            var late = Ally(ctx, SlotPosition.Front);
            ctx.EndPlayerTurn();
            Assert.AreEqual(70, ctx.Player.CurrentHP);
            Assert.AreEqual(60, late.CurrentHP);
            Assert.AreEqual(80, e.CurrentHP);
        }

        // ---------- 재선택 (T6-10·11·12) ----------

        [Test]
        public void T6_10_PlannedTargetDies_Reselects_WithTargetChangedEvent()
        {
            var ctx = Started(7, out var a, out var b, out var e, Atk());
            var intent = ctx.IntentList.Single();
            Kill(ctx, e, a);
            Assert.IsTrue(a.IsDead);
            ctx.EndPlayerTurn();
            Assert.AreEqual(50, b.CurrentHP);
            Assert.AreEqual(IntentExecutionStatus.ExecutedAfterRetarget, ctx.IntentStatusOf(intent.IntentId));
            var ev = Events().Single(x => x.Kind == BattleEventKind.EnemyTargetChanged);
            Assert.AreEqual("TargetDied", ev.ResolutionReason);
            Assert.AreEqual(intent.IntentId.ToString(), ev.IntentId);
            Assert.AreEqual(b.EntityId, ev.TargetEntityId);
            Assert.AreEqual($"{intent.IntentId}:{a.EntityId.Value.Sequence}->{b.EntityId.Value.Sequence}", ev.DetailCode);
        }

        [Test]
        public void T6_11_NewTaunt_Reselects_ExistingTargetStillValid_Keeps()
        {
            var ctx = Started(8, out var a, out var b, out var e, Atk());
            var t = Ally(ctx, SlotPosition.Back, taunt: true);
            ctx.EndPlayerTurn();
            Assert.AreEqual(50, t.CurrentHP);
            Assert.AreEqual("Taunt", Events().Single(x => x.Kind == BattleEventKind.EnemyTargetChanged).ResolutionReason);

            var ctx2 = NewContext(9);
            var a2 = Ally(ctx2, SlotPosition.Front, taunt: true);
            var b2 = Ally(ctx2, SlotPosition.Middle);
            Enemy(ctx2, "K9", SlotPosition.Front, 80, Atk());
            ctx2.StartPlayerTurn(); Rest(a2, b2);
            ctx2.EndPlayerTurn();
            Assert.AreEqual(50, a2.CurrentHP, "도발 개체가 예고 대상이고 유효하면 유지");
            Assert.IsFalse(Events().Any(x => x.Kind == BattleEventKind.EnemyTargetChanged && x.ResolutionReason != "Taunt"));
        }

        [Test]
        public void T6_12_PlannedTargetUntargetable_Reselects()
        {
            var ctx = Started(10, out var a, out var b, out var e, Atk());
            a.Flags.Untargetable = true;
            ctx.EndPlayerTurn();
            Assert.AreEqual(50, b.CurrentHP);
            Assert.AreEqual("TargetUntargetable", Events().Single(x => x.Kind == BattleEventKind.EnemyTargetChanged).ResolutionReason);
        }

        [Test]
        public void T6_08_T5_36_BossBasicAttack_AllAlliesUntargetable_NoTarget_NotPlayer()
        {
            var ctx = NewContext(11);
            var a = Ally(ctx, SlotPosition.Front);
            var boss = Boss(ctx, new BossStep(1, 0, "Attack", 1, null, "FrontLine", false));
            ctx.StartPlayerTurn(); Rest(a);
            var intent = ctx.IntentList.Single();
            a.Flags.Untargetable = true;
            ctx.EndPlayerTurn();
            Assert.AreEqual(80, ctx.Player.CurrentHP);
            Assert.AreEqual(60, a.CurrentHP);
            Assert.AreEqual(IntentExecutionStatus.NoTarget, ctx.IntentStatusOf(intent.IntentId));
            Assert.AreEqual("NoTarget", Resolved().Single().ResolutionReason);
            ctx.StartPlayerTurn();
            Assert.AreEqual(1, ctx.IntentList.Count(), "대상 없음은 차단이 아니므로 패턴을 복구하지 않는다");
        }

        [Test]
        public void T6_33a_PlayerDirectRule_TwoTaunts_FirstAppearance()
        {
            var ctx = NewContext(12);
            var a = Ally(ctx, SlotPosition.Front, taunt: true);
            var b = Ally(ctx, SlotPosition.Middle, taunt: true);
            Enemy(ctx, "K12", SlotPosition.Front, 80, Atk("PlayerDirect"));
            ctx.StartPlayerTurn(); Rest(a, b);
            ctx.EndPlayerTurn();
            Assert.AreEqual(50, a.CurrentHP);
            Assert.AreEqual(60, b.CurrentHP);
            Assert.AreEqual(80, ctx.Player.CurrentHP);
        }

        [Test]
        public void T6_17_BossTwoActions_FirstKillsNextTarget_SecondReselects()
        {
            var ctx = NewContext(13);
            var a = Ally(ctx, SlotPosition.Front, hp: 5);
            var b = Ally(ctx, SlotPosition.Middle);
            var boss = Boss(ctx, new BossStep(1, 0, "Attack", 1, null, "FrontLine", false), new BossStep(1, 0, "Attack", 1, null, "FrontLine", false));
            ctx.StartPlayerTurn(); Rest(a, b);
            Assert.AreEqual(2, ctx.IntentList.Count());
            ctx.EndPlayerTurn();
            Assert.IsTrue(a.IsDead);
            Assert.AreEqual(50, b.CurrentHP, "두 번째 행동은 재선택");
            Assert.AreEqual(1, Events().Count(x => x.Kind == BattleEventKind.EnemyTargetChanged));
        }

        // ---------- 행동자·차단 (T6-15·19·20·31·32) ----------

        [Test]
        public void T6_15_ActorDiesByCounter_RemainingIntentsSkipped_NoJu_StatusActorDied()
        {
            var ctx = NewContext(14);
            var a = Ally(ctx, SlotPosition.Front, atk: 99, taunt: true);
            var dying = Enemy(ctx, "K14", SlotPosition.Front, 5, new EnemyActionDef { ActionId = "H1", ActionType = "Attack", Value = 1, RepeatCount = 2 });
            Enemy(ctx, "K14b", SlotPosition.Middle, 500, Atk("PlayerDirect"));
            ctx.StartPlayerTurn(); a.Command = UnitCommand.Defend; // 일괄 공격 대신 적 턴 반격으로 처치
            var ids = ctx.IntentList.Select(i => i.IntentId).ToList();
            ctx.EndPlayerTurn();
            Assert.IsTrue(dying.IsDead);
            string dbg = "ids=" + string.Join(",", ids) + " res=" + string.Join(",", Resolved().Select(r => r.IntentId + r.ResolutionReason));
            Assert.AreEqual(1, Resolved().Count(r => ids.Take(2).Contains(int.Parse(r.IntentId))), dbg);
            Assert.AreEqual(IntentExecutionStatus.Executed, ctx.IntentStatusOf(ids[0]));
            Assert.AreEqual(IntentExecutionStatus.ActorDied, ctx.IntentStatusOf(ids[1]));
        }

        private RuntimeEnemy TwoActionBoss(BattleContext ctx) => Boss(ctx,
            new BossStep(1, 0, "Attack", 1, null, "FrontLine", false),
            new BossStep(1, 0, "GainShield", 5, null, "Self", false),
            new BossStep(1, 1, "GainShield", 1, null, "Self", false));

        [Test]
        public void T6_19_T6_31_StunAll_Blocked_PatternRestoredOnce()
        {
            var ctx = NewContext(15);
            var a = Ally(ctx, SlotPosition.Front);
            var boss = TwoActionBoss(ctx);
            ctx.StartPlayerTurn(); Rest(a);
            boss.Statuses.Apply(StatusType.Stun, 1, ctx);
            ctx.EndPlayerTurn();
            Assert.AreEqual(2, Resolved().Count(r => r.ResolutionReason == "Blocked"));
            Assert.AreEqual(60, a.CurrentHP);
            ctx.StartPlayerTurn();
            Assert.AreEqual(2, ctx.IntentList.Count(), "같은 순서를 1회만 복구");
        }

        [Test]
        public void T6_31a_BindPartial_SpecialRuns_DirectBlocked_NoRestore()
        {
            var ctx = NewContext(16);
            var a = Ally(ctx, SlotPosition.Front);
            var boss = TwoActionBoss(ctx);
            ctx.StartPlayerTurn(); Rest(a);
            boss.Statuses.Apply(StatusType.Bind, 1, ctx);
            ctx.EndPlayerTurn();
            Assert.AreEqual(1, Resolved().Count(r => r.ResolutionReason == "Blocked"));
            Assert.AreEqual(60, a.CurrentHP);
            Assert.AreEqual(5, boss.Shield);
            ctx.StartPlayerTurn();
            Assert.AreEqual(1, ctx.IntentList.Count(), "복구 없이 다음 순서");
        }

        [Test]
        public void T6_20_BindEnemy_SpecialAction_Executes()
        {
            var ctx = Started(17, out var a, out _, out var e,
                new EnemyActionDef { ActionId = "PS", ActionType = "ApplyStatus", Status = "Poison", Duration = 2 });
            e.Statuses.Apply(StatusType.Bind, 1, ctx);
            ctx.EndPlayerTurn();
            Assert.AreEqual(2, a.Statuses.Stacks(StatusType.Poison), "특수 행동은 Bind에도 실행");
        }

        [Test]
        public void T6_32_DisabledIntent_NoAction_AfterStunRemoved_NoRestore()
        {
            var ctx = NewContext(18);
            var a = Ally(ctx, SlotPosition.Front);
            var boss = TwoActionBoss(ctx);
            boss.Statuses.Apply(StatusType.Stun, 1, ctx);
            ctx.StartPlayerTurn(); Rest(a);
            var intent = ctx.IntentList.Single();
            Assert.AreEqual(IntentState.Disabled, intent.State);
            boss.Statuses.Remove(StatusType.Stun);
            ctx.EndPlayerTurn();
            Assert.AreEqual(0, Resolved().Count);
            Assert.AreEqual(60, a.CurrentHP);
            Assert.AreEqual(IntentExecutionStatus.Disabled, ctx.IntentStatusOf(intent.IntentId));
            ctx.StartPlayerTurn();
            Assert.AreEqual(2, ctx.IntentList.Count(), "패턴이 진행되지 않았으므로 첫 순서");
        }

        // ---------- 광역 (T6-23) ----------

        [Test]
        public void T6_23_AreaScopes_ActualTargets()
        {
            int Run(IntentScope scope, out BattleContext ctx, out RuntimeMonster ally)
            {
                ctx = NewContext(19);
                ally = Ally(ctx, SlotPosition.Front);
                var e = Enemy(ctx, "K19", SlotPosition.Front, 80, Atk());
                ctx.StartPlayerTurn();
                var c = ctx;
                c.ExecuteJudgment(new JudgmentInputRecord("Test"), x =>
                {
                    EnemyAi.Execute(x, e, new EnemyActionDef { ActionId = "BOOM", ActionType = "AoE", Value = 5 }, null, scope);
                    x.Queue.Process();
                });
                return ctx.Player.CurrentHP;
            }
            int hp = Run(IntentScope.MonsterArea, out var c1, out var a1);
            Assert.AreEqual(80, hp); Assert.Less(a1.CurrentHP, 60);
            hp = Run(IntentScope.FullArea, out _, out var a2);
            Assert.Less(hp, 80); Assert.Less(a2.CurrentHP, 60);
            hp = Run(IntentScope.PlayerOnly, out _, out var a3);
            Assert.Less(hp, 80); Assert.AreEqual(60, a3.CurrentHP);
        }

        // ---------- 자격·종료·사건 연결 ----------

        [Test]
        public void NewEnemyThisRound_HasNoAction_AndBattleEndStopsFurtherActions()
        {
            var ctx = NewContext(20);
            var e1 = Enemy(ctx, "K20", SlotPosition.Front, 80, Atk("PlayerDirect"));
            ctx.StartPlayerTurn();
            var late = Enemy(ctx, "K20b", SlotPosition.Middle, 80, Atk("PlayerDirect"));
            ctx.Player.CurrentHP = 5;
            ctx.EndPlayerTurn();
            Assert.AreEqual(BattleOutcome.Defeat, ctx.Outcome);
            Assert.AreEqual(1, Resolved().Count);
            Assert.IsFalse(Resolved().Any(r => r.ActorEntityId.Equals(late.EntityId)));
        }

        [Test]
        public void IntentId_LinksFixedEvent_ResolvedEvent_AndDamageCause()
        {
            var ctx = NewContext(21);
            var e = Enemy(ctx, "K21", SlotPosition.Front, 80, Atk("PlayerDirect"));
            ctx.StartPlayerTurn();
            var intent = ctx.IntentList.Single();
            ctx.EndPlayerTurn();
            var fixedEv = Events().Single(x => x.Kind == BattleEventKind.IntentFixed);
            var resolved = Resolved().Single();
            Assert.AreEqual(intent.IntentId.ToString(), fixedEv.IntentId);
            Assert.AreEqual(fixedEv.IntentId, resolved.IntentId);
            var dmg = Events().First(x => x.Kind == BattleEventKind.DamageApplied);
            Assert.AreEqual(resolved.Sequence, dmg.RootSequence, "피해 사건은 예고 ID 행동 사건에서 이어진다");
        }
    }
}
