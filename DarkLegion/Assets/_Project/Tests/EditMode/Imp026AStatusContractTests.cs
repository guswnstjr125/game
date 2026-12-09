using System.Collections.Generic;
using System.Linq;
using DarkLegion.Core;
using NUnit.Framework;

namespace DarkLegion.Tests.EditMode
{
    /// <summary>IMP-026A 전투 상태이상·Shield (`RD-10` §3~§5, T10-01~07·27·30, `RD-21` T21-09~11).</summary>
    [Category("Stage1")]
    public class Imp026AStatusContractTests
    {
        private sealed class Act : BattleAction
        {
            private readonly System.Action<BattleContext> _run;
            public Act(System.Action<BattleContext> run) { _run = run; }
            public override BattleActionType Type => BattleActionType.Trigger;
            public override void Execute(BattleContext context) => _run(context);
        }

        private BattleContext _ctx;
        private int _id;

        [SetUp]
        public void SetUp()
        {
            _ctx = new BattleContext(2601) { DataVersion = "RD18-V1.0", Cards = StageOneCards.Create() };
            _ctx.Player = new RuntimePlayer("P", 80, new RuntimeDeck(new RuntimeCard[0], _ctx.Random));
            _ctx.EnemyKits = StageOneEnemies.Create();
        }

        private RuntimeMonster Ally(SlotPosition pos = SlotPosition.Front, int hp = 30, int atk = 4, int def = 0)
        {
            var m = new RuntimeMonster("A" + (++_id), "NEC_MON_001", hp, atk, def, null, false);
            Assert.AreEqual(SummonResult.Placed, _ctx.Field.TrySummonAlly(m, pos, _ctx));
            _ctx.Queue.Process();
            return m;
        }

        private RuntimeEnemy Enemy(SlotPosition pos = SlotPosition.Front, string dataId = "ENE_TEST_IDLE", int hp = 50, int atk = 0, int def = 0)
        {
            var e = new RuntimeEnemy("E" + (++_id), dataId, hp, atk, def, false);
            Assert.IsTrue(_ctx.Field.PlaceEnemy(e, pos, _ctx));
            return e;
        }

        /// <summary>일괄 공격과 그 반격이 섞이지 않게 이번 턴 공격 횟수를 쓴 상태로 둔다.</summary>
        private static void NoAttack(RuntimeMonster a) => a.AttacksConsumedThisTurn = 1;

        private void Apply(RuntimeUnit unit, StatusType type, int amount) => unit.Statuses.Apply(type, amount, _ctx);

        private static int Stacks(RuntimeUnit unit, StatusType type) => unit.Statuses.Stacks(type);

        private void OnDeath(RuntimeUnit who, System.Action<BattleContext> run) =>
            _ctx.Triggers.Register(TriggerEventKind.UnitDied, TriggerEffectClass.Other, null,
                (c, info) => ReferenceEquals(info.Subject, who) ? new Act(run) : null);

        private JudgmentEventBatch ApplyInJudgment(RuntimeUnit unit, StatusType type, int amount) =>
            _ctx.ExecuteJudgment(new JudgmentInputRecord("Test"), c => unit.Statuses.Apply(type, amount, c));

        private static int StatusEvents(JudgmentEventBatch batch) => batch.Events.Count(x => x.Kind == BattleEventKind.StatusChanged);

        // ---------- 스택·기간·수명 ----------

        [Test]
        public void T10_01_StackCap20_DurationTakesLarger_StatusesCoexist()
        {
            var e = Enemy();
            _ctx.StartPlayerTurn();
            Apply(e, StatusType.Burn, 15);
            Apply(e, StatusType.Burn, 15);
            Apply(e, StatusType.Poison, 25);
            Apply(e, StatusType.Weak, 2);
            Apply(e, StatusType.Weak, 1);

            Assert.AreEqual(20, Stacks(e, StatusType.Burn));
            Assert.AreEqual(20, Stacks(e, StatusType.Poison));
            Assert.AreEqual(2, Stacks(e, StatusType.Weak), "기간은 합산하지 않고 큰 값");
            Assert.AreEqual(0, StatusEvents(ApplyInJudgment(e, StatusType.Burn, 1)), "상한에서 무변화면 사건 없음");
        }

        [Test]
        public void T10_02_EnemyPhaseStun_GraceOnce_SameOrShorterIsNoChange()
        {
            var a = Ally();
            Enemy();
            _ctx.StartPlayerTurn();
            _ctx.State = BattleState.EnemyPhase;
            var first = ApplyInJudgment(a, StatusType.Stun, 1);
            var again = ApplyInJudgment(a, StatusType.Stun, 1);

            Assert.AreEqual(1, StatusEvents(first));
            Assert.AreEqual(0, StatusEvents(again));
            _ctx.EndRound();
            Assert.AreEqual(1, Stacks(a, StatusType.Stun), "첫 라운드 종료는 유예");

            // 유예를 다 쓴 뒤 같은 값 재부여는 유예를 새로 만들지 않는다.
            _ctx.StartPlayerTurn();
            _ctx.State = BattleState.EnemyPhase;
            Assert.AreEqual(0, StatusEvents(ApplyInJudgment(a, StatusType.Stun, 1)));
            _ctx.EndRound();
            Assert.AreEqual(0, Stacks(a, StatusType.Stun));

            _ctx.StartPlayerTurn();
            Apply(a, StatusType.Stun, 1);
            _ctx.State = BattleState.EnemyPhase;
            Apply(a, StatusType.Stun, 2);
            Apply(a, StatusType.Stun, 3);
            _ctx.EndRound();
            Assert.AreEqual(3, Stacks(a, StatusType.Stun), "긴 갱신의 유예는 누적하지 않는다");
            _ctx.StartPlayerTurn();
            _ctx.EndRound();
            Assert.AreEqual(2, Stacks(a, StatusType.Stun));
        }

        [Test]
        public void LifetimeKey_StaysOnRefresh_ChangesOnReapply_NeverReused()
        {
            var e = Enemy();
            Assert.AreEqual(0, e.Statuses.LifetimeKey(StatusType.Burn));
            Apply(e, StatusType.Burn, 2);
            int first = e.Statuses.LifetimeKey(StatusType.Burn);
            Apply(e, StatusType.Burn, 2);
            Assert.AreEqual(first, e.Statuses.LifetimeKey(StatusType.Burn));
            e.Statuses.Remove(StatusType.Burn);
            Assert.AreEqual(0, e.Statuses.LifetimeKey(StatusType.Burn));
            Apply(e, StatusType.Burn, 2);
            Assert.Greater(e.Statuses.LifetimeKey(StatusType.Burn), first);
        }

        // ---------- 라운드 종료 틱 ----------

        [Test]
        public void T10_03_RemovedOrDeadCandidateSkipped_ChangedStackKeepsFixedDamage()
        {
            var first = Ally(SlotPosition.Front, hp: 3);
            var second = Ally(SlotPosition.Middle, hp: 30);
            var third = Ally(SlotPosition.Back, hp: 30);
            var e = Enemy();
            _ctx.StartPlayerTurn();
            Apply(first, StatusType.Burn, 5);
            Apply(first, StatusType.Poison, 5);
            Apply(second, StatusType.Poison, 4);
            Apply(third, StatusType.Poison, 3);
            Apply(e, StatusType.Poison, 2);
            OnDeath(first, c =>
            {
                second.Statuses.Remove(StatusType.Poison);
                third.Statuses.Apply(StatusType.Poison, 10, c);
            });

            _ctx.EndRound();

            Assert.IsTrue(first.IsDead);
            Assert.AreEqual(30, second.CurrentHP, "제거된 상태의 틱은 무효");
            Assert.AreEqual(27, third.CurrentHP, "시작 시 고정한 3");
            Assert.AreEqual(13, Stacks(third, StatusType.Poison));
            Assert.AreEqual(48, e.CurrentHP);
        }

        [Test]
        public void TickOrder_AlliesThenEnemiesByAppearance_ThenPlayer_BurnBeforePoison()
        {
            var back = Ally(SlotPosition.Back);
            var front = Ally(SlotPosition.Front);
            var e = Enemy();
            _ctx.StartPlayerTurn();
            Apply(_ctx.Player, StatusType.Poison, 1);
            Apply(e, StatusType.Poison, 2);
            Apply(front, StatusType.Poison, 3);
            Apply(back, StatusType.Poison, 5);
            Apply(back, StatusType.Burn, 4);
            _ctx.Allies.Reverse(); // 컬렉션 순서에 의존하지 않는다

            var batch = _ctx.ExecuteJudgment(new JudgmentInputRecord("Test"), c => c.EndRound());

            CollectionAssert.AreEqual(new[] { -4, -5, -3, -2, -1 },
                batch.Events.Where(x => x.Kind == BattleEventKind.DamageApplied).Select(x => -System.Math.Abs(x.DeltaValue.Value)).ToArray());
        }

        [Test]
        public void T10_04_ShieldPartitions_TickAbsorbsNormalFirst_RestCarries_Cap99()
        {
            var a = Ally();
            Enemy();
            _ctx.StartPlayerTurn();
            Apply(a, StatusType.Shield, 5);
            _ctx.State = BattleState.EnemyPhase;
            Apply(a, StatusType.Shield, 4);
            Apply(a, StatusType.Poison, 6);

            _ctx.EndRound();

            Assert.AreEqual(30, a.CurrentHP);
            Assert.AreEqual(3, a.Shield);
            _ctx.StartPlayerTurn();
            Apply(a, StatusType.Shield, 200);
            Assert.AreEqual(99, a.Shield);
            _ctx.State = BattleState.EnemyPhase;
            Apply(a, StatusType.Shield, 50);
            Assert.AreEqual(99, a.Shield);
        }

        [Test]
        public void T10_30_NewAndReappliedDuringTick_AreNotTickedOrDecremented()
        {
            var first = Ally(SlotPosition.Front, hp: 1);
            var reapplied = Ally(SlotPosition.Middle, hp: 30);
            var fresh = Ally(SlotPosition.Back, hp: 30);
            var kept = Enemy();
            _ctx.StartPlayerTurn();
            Apply(first, StatusType.Poison, 1);
            Apply(reapplied, StatusType.Burn, 3);
            Apply(kept, StatusType.Burn, 2);
            OnDeath(first, c =>
            {
                reapplied.Statuses.Remove(StatusType.Burn);
                reapplied.Statuses.Apply(StatusType.Burn, 7, c);
                fresh.Statuses.Apply(StatusType.Burn, 5, c);
                kept.Statuses.Apply(StatusType.Burn, 3, c);
            });

            _ctx.EndRound();

            Assert.AreEqual(30, reapplied.CurrentHP, "새 수명은 기존 틱 후보가 아니다");
            Assert.AreEqual(7, Stacks(reapplied, StatusType.Burn), "새 수명은 차감하지 않는다");
            Assert.AreEqual(30, fresh.CurrentHP);
            Assert.AreEqual(5, Stacks(fresh, StatusType.Burn));
            Assert.AreEqual(48, kept.CurrentHP, "시작 시 고정한 2");
            Assert.AreEqual(4, Stacks(kept, StatusType.Burn), "같은 수명은 현재 스택 5에서 1 차감");
        }

        [Test]
        public void T10_27_RoundEndLethal_ChainRunsThenPlayerDeathWins()
        {
            var e = Enemy(hp: 2);
            _ctx.StartPlayerTurn();
            _ctx.Player.CurrentHP = 5;
            Apply(e, StatusType.Poison, 2);
            bool chained = false;
            OnDeath(e, c =>
            {
                chained = true;
                c.Queue.EnqueueTrigger(new DamageAction { Target = c.Player, BaseDamage = 9, IsStatusTick = true });
            });

            var outcome = _ctx.EndRound();

            Assert.IsTrue(chained);
            Assert.AreEqual(BattleOutcome.Defeat, outcome);
        }

        [Test]
        public void StatusDeath_RefillsImmediately_NewEnemyDoesNotTickOrActThatRound()
        {
            var a = Ally();
            var dying = Enemy(hp: 3);
            var waiting = new RuntimeEnemy("W", "ENE_TEST_HIT8", 20, 8, 0, false);
            Assert.IsTrue(_ctx.TryEnqueueReserveEnemy(waiting));
            _ctx.StartPlayerTurn();
            Apply(dying, StatusType.Poison, 3);

            _ctx.EndPlayerTurn();

            Assert.IsTrue(dying.IsDead);
            Assert.IsTrue(_ctx.Enemies.Contains(waiting), "즉시 충원");
            Assert.AreEqual(30, a.CurrentHP, "등장 라운드에는 행동하지 않는다");
        }

        // ---------- 행동 차단 ----------

        [Test]
        public void T10_05_Stun_NoForecast_ReleaseDoesNotRegenerate()
        {
            var a = Ally();
            var e = Enemy(dataId: "ENE_TEST_HIT8", atk: 8);
            Apply(e, StatusType.Stun, 1);
            _ctx.StartPlayerTurn();
            Assert.AreEqual(IntentKind.None, _ctx.IntentOf(e));
            e.Statuses.Remove(StatusType.Stun);
            NoAttack(a);

            _ctx.EndPlayerTurn();

            Assert.AreEqual(30, a.CurrentHP);
        }

        [Test]
        public void T10_05_Bind_KeepsAttackForecast_BlocksAtExecution_OrRunsIfReleased()
        {
            var a = Ally();
            var e = Enemy(dataId: "ENE_TEST_HIT8", atk: 8);
            Apply(e, StatusType.Bind, 2);
            _ctx.StartPlayerTurn();
            Assert.AreNotEqual(IntentKind.None, _ctx.IntentOf(e));
            long rng = _ctx.Random.ConsumedCount;
            NoAttack(a);
            _ctx.EndPlayerTurn();
            Assert.AreEqual(30, a.CurrentHP);
            Assert.AreEqual(rng, _ctx.Random.ConsumedCount, "차단 경로는 난수를 쓰지 않는다");

            _ctx.StartPlayerTurn();
            e.Statuses.Remove(StatusType.Bind);
            NoAttack(a);
            _ctx.EndPlayerTurn();
            Assert.Less(a.CurrentHP, 30);
        }

        [Test]
        public void T10_05_Bind_DoesNotBlockSpecialAction()
        {
            var a = Ally();
            var e = Enemy(dataId: "ENE_TEST_AOE4", atk: 4);
            Apply(e, StatusType.Bind, 1);
            _ctx.StartPlayerTurn();
            _ctx.EndPlayerTurn();

            Assert.Less(a.CurrentHP, 30);
        }

        [Test]
        public void T10_06_AllyBlocked_BonusDoesNotBypass_CounterStays_NoPropagation()
        {
            var bound = Ally(SlotPosition.Front, atk: 4);
            var e = Enemy(dataId: "ENE_TEST_HIT8", atk: 8);
            _ctx.StartPlayerTurn();
            _ctx.StartPlayerTurn();
            Apply(bound, StatusType.Bind, 2);
            bound.BonusAttacksThisTurn = 2;

            Assert.IsFalse(bound.Statuses.CanDirectAttack);
            Assert.IsTrue(bound.Statuses.CanUseAbility, "Bind는 직접 공격만");
            Assert.AreEqual(0, bound.AttacksConsumedThisTurn);

            _ctx.EndPlayerTurn(); // 적이 공격 → 반격
            Assert.Less(e.CurrentHP, 50, "Bind 상태에서도 반격");
        }

        [Test]
        public void T10_06_Stun_BlocksEverythingButCounter_AndPlayerInputRemains()
        {
            var a = Ally(atk: 4);
            var e = Enemy();
            _ctx.StartPlayerTurn();
            _ctx.EndPlayerTurn();
            _ctx.StartPlayerTurn();
            Apply(a, StatusType.Stun, 2);
            Apply(e, StatusType.Stun, 2);
            a.BonusAttacksThisTurn = 2;

            Assert.IsFalse(a.Statuses.CanDirectAttack);
            Assert.IsFalse(a.Statuses.CanUseAbility);
            Assert.AreEqual(AttackRejection.ActionBlocked, _ctx.TryAttack(a, e).Rejection);
            Assert.AreEqual(0, a.AttacksConsumedThisTurn);
            a.Statuses.Remove(StatusType.Stun);
            Assert.IsTrue(_ctx.TryAttack(a, e).Accepted);
            _ctx.EndPlayerTurn();
            Assert.AreNotEqual(BattleState.PlayerPhase, _ctx.State, "개체 차단은 턴 종료 입력을 막지 않는다");
        }

        private RuntimeEnemy TwoActionBoss()
        {
            _ctx.BossPatterns = new BossPatternCatalog();
            _ctx.BossPatterns.Add("BOSS_TEST",
                new BossStep(1, 0, "Attack", 1, null, "FrontLine", false),
                new BossStep(1, 0, "GainShield", 5, null, "Self", false),
                new BossStep(1, 1, "GainShield", 1, null, "Self", false));
            var boss = new RuntimeEnemy("B", "BOSS_TEST", 100, 8, 0, true);
            Assert.IsTrue(_ctx.Field.PlaceBoss(boss, _ctx));
            return boss;
        }

        [Test]
        public void T10_07_OneOfTwoBlocked_PatternAdvances()
        {
            var a = Ally();
            var boss = TwoActionBoss();
            Apply(boss, StatusType.Bind, 1);
            _ctx.StartPlayerTurn();
            NoAttack(a);
            _ctx.EndPlayerTurn();
            Assert.AreEqual(30, a.CurrentHP, "직접 공격만 차단");
            Assert.AreEqual(5, boss.Shield, "특수 행동 실행");

            _ctx.StartPlayerTurn();
            Assert.AreEqual(1, _ctx.Intents[boss].Count, "복구 없이 다음 순서");
        }

        [Test]
        public void T10_07_AllBlocked_PatternRestoredOnce()
        {
            Ally();
            var boss = TwoActionBoss();
            _ctx.StartPlayerTurn();
            Apply(boss, StatusType.Stun, 1);
            _ctx.EndPlayerTurn();

            _ctx.StartPlayerTurn();
            Assert.AreEqual(2, _ctx.Intents[boss].Count, "같은 순서의 두 행동을 다시 예고");
        }

        // ---------- 부활·세션 경계 ----------

        [Test]
        public void BattleEnd_ClearsStatusesAndTimedBuffs()
        {
            var a = Ally(atk: 4);
            Enemy();
            _ctx.StartPlayerTurn();
            Apply(a, StatusType.Poison, 3);
            Assert.IsTrue(_ctx.TryApplyTimedAttackBuff(a, "RD15_C_G05", 2, 2));

            _ctx.EndBattleCleanup();

            Assert.AreEqual(0, Stacks(a, StatusType.Poison));
            Assert.AreEqual(4, _ctx.EffectiveAttack(a));
        }

        // ---------- RD-21 §21 ----------

        [Test]
        public void T21_09_TimedAttackBuff_TwoRounds_NoSecondCopy_ExpiresAtRoundTwoEnd()
        {
            var a = Ally(atk: 4);
            Enemy();
            _ctx.StartPlayerTurn();
            Assert.IsTrue(_ctx.TryApplyTimedAttackBuff(a, "RD15_C_G05", 2, 2));
            Assert.AreEqual(6, _ctx.EffectiveAttack(a));
            _ctx.EndRound();

            _ctx.StartPlayerTurn();
            Assert.AreEqual(6, _ctx.EffectiveAttack(a));
            Assert.IsFalse(_ctx.TryApplyTimedAttackBuff(a, "RD15_C_G05", 2, 2), "중복 사용 거절");
            Assert.AreEqual(6, _ctx.EffectiveAttack(a));
            _ctx.EndRound();

            Assert.AreEqual(4, _ctx.EffectiveAttack(a));
        }

        [Test]
        public void T21_10_Weak_TwoRounds_ReducesBothHits_DoesNotBlock()
        {
            var a = Ally(hp: 100);
            var e = Enemy(dataId: "ENE_TEST_HIT8", atk: 8);
            _ctx.StartPlayerTurn();
            Apply(e, StatusType.Weak, 2);
            Assert.IsTrue(e.Statuses.CanDirectAttack);

            NoAttack(a);
            _ctx.EndPlayerTurn();
            int firstHit = 100 - a.CurrentHP;
            _ctx.StartPlayerTurn();
            NoAttack(a);
            _ctx.EndPlayerTurn();
            int secondHit = 100 - firstHit - a.CurrentHP;

            Assert.AreEqual(6, firstHit, "8 × 0.75");
            Assert.AreEqual(6, secondHit);
            Assert.AreEqual(0, Stacks(e, StatusType.Weak));
        }

        [Test]
        public void T21_11_DamageThenBurn_LivingTargetTicks_KilledTargetGetsNone()
        {
            var survivor = Enemy(SlotPosition.Front, hp: 5, def: 1);
            var killed = Enemy(SlotPosition.Middle, hp: 1);
            _ctx.StartPlayerTurn();
            foreach (var target in new[] { survivor, killed })
            {
                _ctx.Queue.EnqueueMain(new DamageAction { Source = _ctx.Player, Target = target, BaseDamage = 2 });
                _ctx.Queue.EnqueueMain(new Act(c => { if (!target.IsDead) target.Statuses.Apply(StatusType.Burn, 1, c); }));
            }
            _ctx.Queue.Process();
            Assert.AreEqual(4, survivor.CurrentHP);
            Assert.IsTrue(killed.IsDead);
            Assert.AreEqual(0, Stacks(killed, StatusType.Burn));

            _ctx.EndRound();

            Assert.AreEqual(3, survivor.CurrentHP);
        }
    }
}
