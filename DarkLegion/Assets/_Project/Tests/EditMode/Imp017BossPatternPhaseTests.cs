using System.Collections.Generic;
using System.Linq;
using DarkLegion.Core;
using NUnit.Framework;

namespace DarkLegion.Tests.EditMode
{
    /// <summary>
    /// IMP-017: 보스 패턴·처형(RD16 §8)·5층 페이즈(RD16 §9)·보스 사망 승리(RD05-V04·V08, RD04-B08). T6-09·T6-28.
    /// </summary>
    [Category("Stage1")]
    public class Imp017BossPatternPhaseTests
    {
        private int _id;
        private RecordingBattleEventSink _sink;

        private BattleContext NewContext(int seed = 7001)
        {
            var ctx = new BattleContext(seed) { DataVersion = "RD18-V1.0", Cards = StageOneCards.Create() };
            ctx.Player = new RuntimePlayer("P", 80, new RuntimeDeck(new RuntimeCard[0], ctx.Random));
            ctx.EnemyKits = new EnemyKitCatalog();
            _sink = new RecordingBattleEventSink();
            ctx.EventSink = _sink;
            return ctx;
        }

        private RuntimeMonster Ally(BattleContext ctx, SlotPosition pos, int maxHp = 10, int hp = -1, int atk = 3, bool taunt = false)
        {
            var m = new RuntimeMonster("A" + (++_id), "NEC_MON_001", maxHp, atk, 0, null, false);
            Assert.AreEqual(SummonResult.Placed, ctx.Field.TrySummonAlly(m, pos, ctx));
            ctx.Queue.Process();
            if (hp >= 0) m.CurrentHP = hp;
            if (taunt) m.Statuses.Apply(StatusType.Taunt, 1, ctx);
            return m;
        }

        private RuntimeEnemy Boss(BattleContext ctx, int hp, int atk, params BossStep[] steps)
        {
            ctx.BossPatterns = new BossPatternCatalog();
            ctx.BossPatterns.Add("BOSS_T", steps);
            var b = new RuntimeEnemy("B" + (++_id), "BOSS_T", hp, atk, 0, true);
            Assert.IsTrue(ctx.Field.PlaceBoss(b, ctx));
            return b;
        }

        private static BossStep Step(int index, string action, int damage = 1) => new BossStep(1, index, action, damage, null, "FrontLine", false);

        private static BossStep[] FivePattern() => new[]
        {
            Step(0, "SingleAttack"), Step(1, "SingleAttack"), Step(2, "SingleAttack"),
            Step(3, "PhaseAoE", 4), Step(4, "SingleAttack"), Step(5, "SingleAttack")
        };

        private static void Rest(params RuntimeMonster[] a) { foreach (var x in a) x.AttacksConsumedThisTurn = 1; }
        private IEnumerable<BattleEventRecord> Events() => _sink.SnapshotBatches().SelectMany(b => b.Events);
        private List<BattleEventRecord> Resolved() => Events().Where(e => e.Kind == BattleEventKind.EnemyActionResolved).ToList();

        private static void Hit(BattleContext ctx, RuntimeUnit source, RuntimeUnit target, int amount) =>
            ctx.ExecuteJudgment(new JudgmentInputRecord("Test"), c =>
            {
                c.Queue.EnqueueMain(new DamageAction { Source = source, Target = target, BaseDamage = amount, IsStatusTick = true, IgnoreShield = true });
                c.Queue.Process();
            });

        // ---------- 처형 (RD16 §8) ----------

        private BattleContext ExecutionSetup(int hp, int shield, out RuntimeMonster ally, out RuntimeEnemy boss, int seed = 7010)
        {
            var ctx = NewContext(seed);
            ally = Ally(ctx, SlotPosition.Front, maxHp: 10, hp: hp);
            boss = Boss(ctx, 42, 4, Step(0, "Execution"));
            ctx.StartPlayerTurn(); Rest(ally);
            if (shield > 0) ally.Statuses.Apply(StatusType.Shield, shield, ctx);
            return ctx;
        }

        [TestCase(6, 0, 2, TestName = "Execution_Hp6_NotMet_NormalDirectAttack")]
        [TestCase(5, 0, 0, TestName = "Execution_Hp5_Met_HpToZero")]
        [TestCase(4, 0, 0, TestName = "Execution_Hp4_Met_HpToZero")]
        [TestCase(5, 5, 0, TestName = "Execution_Hp5_Shield5_ShieldIgnored")]
        public void Execution_Boundary(int hp, int shield, int expectedHp)
        {
            var ctx = ExecutionSetup(hp, shield, out var ally, out var boss);
            ctx.EndPlayerTurn();
            Assert.AreEqual(expectedHp, System.Math.Max(0, ally.CurrentHP));
            Assert.AreEqual(expectedHp == 0, ally.IsDead);
            Assert.AreEqual(42 - 3, boss.CurrentHP, "반격은 대상 피해 적용 전에 확정되어 사망해도 적용된다 (RD05-C05)");
        }

        [Test]
        public void Execution_PlannedHp5_ExecutionHp6_IsNormalAttack()
        {
            var ctx = ExecutionSetup(5, 0, out var ally, out _);
            ally.CurrentHP = 6;
            ctx.EndPlayerTurn();
            Assert.AreEqual(2, ally.CurrentHP);
        }

        [Test]
        public void Execution_TauntHp6_OtherHp4_TauntGetsNormalAttack_NoSkip()
        {
            var ctx = NewContext(7011);
            var taunt = Ally(ctx, SlotPosition.Front, hp: 6, taunt: true);
            var weak = Ally(ctx, SlotPosition.Middle, hp: 4);
            Boss(ctx, 42, 4, Step(0, "Execution"));
            ctx.StartPlayerTurn(); Rest(taunt, weak);
            ctx.EndPlayerTurn();
            Assert.AreEqual(2, taunt.CurrentHP);
            Assert.AreEqual(4, weak.CurrentHP);
        }

        [Test]
        public void Execution_NoAllies_NormalAttackOnPlayer_NeverExecutesPlayer()
        {
            var ctx = NewContext(7012);
            Boss(ctx, 42, 4, Step(0, "Execution"));
            ctx.Player.CurrentHP = 10;
            ctx.StartPlayerTurn();
            ctx.EndPlayerTurn();
            Assert.AreEqual(6, ctx.Player.CurrentHP);
        }

        [Test]
        public void Execution_IsDirectAttack_BlockedByBind_NoOtherAction_PatternRestored()
        {
            var ctx = ExecutionSetup(5, 0, out var ally, out var boss);
            boss.Statuses.Apply(StatusType.Bind, 1, ctx);
            ctx.EndPlayerTurn();
            Assert.AreEqual(5, ally.CurrentHP);
            Assert.AreEqual("Blocked", Resolved().Single().ResolutionReason);
        }

        // ---------- 5층 페이즈 (RD16 §9) ----------

        [Test]
        public void Phase_Boundary_26_IsPhase1_25_IsPhase2_OnceOnly_NoRevert()
        {
            var ctx = NewContext(7020);
            var a = Ally(ctx, SlotPosition.Front);
            var boss = Boss(ctx, 50, 5, FivePattern());
            ctx.StartPlayerTurn(); Rest(a);
            Hit(ctx, a, boss, 24);
            Assert.AreEqual(26, boss.CurrentHP);
            Assert.AreEqual(1, ctx.BossPhaseOf(boss));
            Hit(ctx, a, boss, 1);
            Assert.AreEqual(2, ctx.BossPhaseOf(boss));
            Hit(ctx, a, boss, 3); Hit(ctx, a, boss, 3);
            ctx.ExecuteJudgment(new JudgmentInputRecord("Heal"), c => c.Heal(boss, 20));
            Assert.AreEqual(2, ctx.BossPhaseOf(boss), "회복으로 25를 넘어도 되돌리지 않는다");
            Assert.AreEqual(1, Events().Count(e => e.Kind == BattleEventKind.BossPhaseChanged), "전투당 1회");
        }

        [Test]
        public void Phase_DuringPlayerTurn_KeepsIntent_NewPhaseFromNextRound_NoPatternReset_NoExtraRandom()
        {
            var ctx = NewContext(7021);
            var a = Ally(ctx, SlotPosition.Front, maxHp: 100);
            var boss = Boss(ctx, 50, 5, FivePattern());
            ctx.StartPlayerTurn(); Rest(a);
            var before = ctx.IntentList.Select(i => (i.IntentId, i.ActionId, i.Category)).ToList();
            long rng = ctx.Random.ConsumedCount;
            Hit(ctx, a, boss, 30);
            Assert.AreEqual(2, ctx.BossPhaseOf(boss));
            CollectionAssert.AreEqual(before, ctx.IntentList.Select(i => (i.IntentId, i.ActionId, i.Category)).ToList(), "이번 라운드 예고 유지 (T6-28)");
            Assert.AreEqual(rng, ctx.Random.ConsumedCount);
            ctx.EndPlayerTurn();
            ctx.StartPlayerTurn();
            var next = ctx.IntentList.Single();
            Assert.AreEqual(IntentCategory.FullArea, next.Category, "페이즈 2 광역이 다음 기본 공격 하나를 대체");
            Assert.IsTrue(next.ActionId.Contains("T1") == false && next.ActionId.EndsWith("Area"));
        }

        [Test]
        public void Phase1Area_AtStage4_ThenBasicAttacks_Phase2AreaOnce()
        {
            var ctx = NewContext(7022);
            var a = Ally(ctx, SlotPosition.Front, maxHp: 500);
            var boss = Boss(ctx, 50, 5, FivePattern());
            var cats = new List<IntentCategory>();
            for (int r = 0; r < 5; r++)
            {
                ctx.StartPlayerTurn(); Rest(a);
                cats.Add(ctx.IntentList.Single().Category);
                if (r == 4) Hit(ctx, a, boss, 30);
                ctx.EndPlayerTurn();
            }
            ctx.StartPlayerTurn();
            cats.Add(ctx.IntentList.Single().Category);
            CollectionAssert.AreEqual(new[] { IntentCategory.DirectAttack, IntentCategory.DirectAttack, IntentCategory.DirectAttack, IntentCategory.FullArea,
                IntentCategory.DirectAttack, IntentCategory.FullArea }, cats);
        }

        [Test]
        public void Phase2Before_Stage4_AbandonsPhase1Area_Phase2AreaReplacesNextBasicAttack_Stage4BecomesBasic()
        {
            var ctx = NewContext(7023);
            var a = Ally(ctx, SlotPosition.Front, maxHp: 500);
            var boss = Boss(ctx, 50, 5, FivePattern());
            var cats = new List<IntentCategory>();
            ctx.StartPlayerTurn(); Rest(a); cats.Add(ctx.IntentList.Single().Category);
            Hit(ctx, a, boss, 30); ctx.EndPlayerTurn();
            for (int r = 0; r < 4; r++) { ctx.StartPlayerTurn(); Rest(a); cats.Add(ctx.IntentList.Single().Category); ctx.EndPlayerTurn(); }
            CollectionAssert.AreEqual(new[] { IntentCategory.DirectAttack, IntentCategory.FullArea, IntentCategory.DirectAttack, IntentCategory.DirectAttack, IntentCategory.DirectAttack }, cats,
                "광역은 페이즈당 1회 — 4단계 자리는 기본 공격이 된다");
        }

        [Test]
        public void Phase_AreaHitsAllLivingAlliesAndPlayer_NoCounter_DefAndShieldApply()
        {
            var ctx = NewContext(7024);
            var a = Ally(ctx, SlotPosition.Front, maxHp: 50);
            var s = Ally(ctx, SlotPosition.Middle, maxHp: 50);
            Boss(ctx, 50, 5, Step(0, "PhaseAoE", 4));
            ctx.StartPlayerTurn(); Rest(a, s);
            s.Statuses.Apply(StatusType.Shield, 3, ctx);
            ctx.EndPlayerTurn();
            Assert.AreEqual(46, a.CurrentHP);
            Assert.AreEqual(49, s.CurrentHP, "Shield 3 흡수 후 1");
            Assert.AreEqual(76, ctx.Player.CurrentHP);
        }

        // ---------- 보스 사망·승리 (RD05-V04·V08, RD04-B08) ----------

        [Test]
        public void BossDeath_InOneGroup_NoPhaseTransition_VictoryWithMinionAlive()
        {
            var ctx = NewContext(7030);
            var a = Ally(ctx, SlotPosition.Front);
            var boss = Boss(ctx, 50, 5, FivePattern());
            var minion = new RuntimeEnemy("M1", "MIN", 20, 2, 0, false);
            Assert.IsTrue(ctx.Field.PlaceEnemy(minion, SlotPosition.Front, ctx));
            ctx.StartPlayerTurn(); Rest(a);
            Hit(ctx, a, boss, 9999);
            Assert.IsTrue(boss.IsDead);
            Assert.IsFalse(Events().Any(e => e.Kind == BattleEventKind.BossPhaseChanged));
            Assert.AreEqual(BattleOutcome.Victory, ctx.Outcome);
        }

        [Test]
        public void PlayerAndBossDieTogether_IsDefeat()
        {
            var ctx = NewContext(7031);
            var boss = Boss(ctx, 50, 5, FivePattern());
            ctx.StartPlayerTurn();
            ctx.ExecuteJudgment(new JudgmentInputRecord("Both"), c =>
            {
                c.Queue.EnqueueMain(new DamageAction { Source = boss, Target = boss, BaseDamage = 9999, IsStatusTick = true, IgnoreShield = true });
                c.Queue.EnqueueMain(new DamageAction { Source = boss, Target = c.Player, BaseDamage = 9999, IsStatusTick = true, IgnoreShield = true });
                c.Queue.Process();
            });
            Assert.AreEqual(BattleOutcome.Defeat, ctx.Outcome);
        }

        [Test]
        public void AfterBossVictory_NoFurtherEnemyActions()
        {
            var ctx = NewContext(7032);
            var boss = Boss(ctx, 50, 5, FivePattern());
            ctx.StartPlayerTurn();
            Hit(ctx, ctx.Player, boss, 9999);
            Assert.AreEqual(BattleOutcome.Victory, ctx.Outcome);
            int before = Resolved().Count;
            ctx.EndPlayerTurn();
            Assert.AreEqual(before, Resolved().Count);
            Assert.IsFalse(Events().Any(e => e.Kind == BattleEventKind.BossPhaseChanged));
        }

        // ---------- 패턴·T6-09 ----------

        [Test]
        public void Pattern_CyclesAndMultiAction_ExecuteInStepOrder()
        {
            var ctx = NewContext(7040);
            var a = Ally(ctx, SlotPosition.Front, maxHp: 500);
            Boss(ctx, 200, 2,
                Step(0, "SingleAttack"), Step(0, "GainShield", 5),
                Step(1, "SingleAttack"));
            var seen = new List<string>();
            for (int r = 0; r < 3; r++)
            {
                ctx.StartPlayerTurn(); Rest(a);
                seen.Add(string.Join("+", ctx.IntentList.Select(i => i.Category.ToString())));
                ctx.EndPlayerTurn();
            }
            CollectionAssert.AreEqual(new[] { "DirectAttack+Buff", "DirectAttack", "DirectAttack+Buff" }, seen);
            var actors = Resolved().Select(r => r.IntentId).ToList();
            CollectionAssert.AreEqual(actors.OrderBy(int.Parse).ToList(), actors, "예고 순서대로 실행");
        }

        [Test]
        public void T6_09_BossSpecialPlayerTarget_WithAllies_ExecutesOnPlayer()
        {
            var ctx = NewContext(7041);
            var a = Ally(ctx, SlotPosition.Front, maxHp: 50);
            Boss(ctx, 50, 5, new BossStep(1, 0, "CrystalDrain", 1, null, "Player", false));
            ctx.StartPlayerTurn(); Rest(a);
            int before = ctx.Player.NextTurnCrystal;
            ctx.EndPlayerTurn();
            Assert.AreEqual(before - 1, ctx.Player.NextTurnCrystal);
            Assert.AreEqual(50, a.CurrentHP);
        }

        // ---------- PM 경계 검증: 전환 시점 ----------

        [Test]
        public void Phase_TriggerHealAfterDamageGroup_DoesNotMaskTransition()
        {
            var ctx = NewContext(7050);
            var a = Ally(ctx, SlotPosition.Front);
            var boss = Boss(ctx, 50, 5, FivePattern());
            ctx.StartPlayerTurn(); Rest(a);
            ctx.ExecuteJudgment(new JudgmentInputRecord("DmgThenHeal"), c =>
            {
                c.Queue.EnqueueMain(new DamageAction { Source = a, Target = boss, BaseDamage = 30, IsStatusTick = true, IgnoreShield = true });
                c.Queue.EnqueueMain(new EffectAction(BattleActionType.Trigger, "Heal", x => x.Heal(boss, 30)));
                c.Queue.Process();
            });
            Assert.AreEqual(2, ctx.BossPhaseOf(boss), "피해 묶음 직후 20 → 페이즈 2, 뒤따르는 회복은 되돌리지 않음");
            Assert.AreEqual(1, Events().Count(e => e.Kind == BattleEventKind.BossPhaseChanged));
        }

        [Test]
        public void Phase_NonDamageActionsAndHeal_NeverTransition()
        {
            var ctx = NewContext(7051);
            var a = Ally(ctx, SlotPosition.Front);
            var boss = Boss(ctx, 50, 5, FivePattern());
            ctx.StartPlayerTurn(); Rest(a);
            Hit(ctx, a, boss, 20); // HP 30
            ctx.ExecuteJudgment(new JudgmentInputRecord("NonDamage"), c =>
            {
                c.Queue.EnqueueMain(new EffectAction(BattleActionType.Trigger, "Noop", x => { }));
                c.Heal(boss, 10);
                c.Queue.Process();
            });
            Assert.AreEqual(1, ctx.BossPhaseOf(boss));
            Assert.IsFalse(Events().Any(e => e.Kind == BattleEventKind.BossPhaseChanged));
        }

        [Test]
        public void Phase_PlayerDeathConfirmedInSameJu_NoUnneededTransition_Defeat()
        {
            var ctx = NewContext(7052);
            var boss = Boss(ctx, 50, 5, FivePattern());
            ctx.StartPlayerTurn();
            ctx.ExecuteJudgment(new JudgmentInputRecord("PlayerDiesThenBossHit"), c =>
            {
                c.Queue.EnqueueMain(new DamageAction { Source = boss, Target = c.Player, BaseDamage = 9999, IsStatusTick = true, IgnoreShield = true });
                c.Queue.EnqueueMain(new DamageAction { Source = boss, Target = boss, BaseDamage = 30, IsStatusTick = true, IgnoreShield = true });
                c.Queue.Process();
            });
            Assert.IsFalse(Events().Any(e => e.Kind == BattleEventKind.BossPhaseChanged));
            Assert.AreEqual(BattleOutcome.Defeat, ctx.Outcome);
        }
    }
}
