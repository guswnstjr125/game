using System.Collections.Generic;
using DarkLegion.Core;
using NUnit.Framework;

namespace DarkLegion.Tests.EditMode
{
    [Category("Stage1")]
    public class QueueAndBattleTests
    {
        /// <summary>실행 순서를 기록하고, 필요하면 실행 중에 다른 큐에 액션을 넣는 테스트용 액션.</summary>
        private sealed class Probe : BattleAction
        {
            private readonly string _name;
            private readonly List<string> _log;
            public System.Action<BattleContext> OnExecute;

            public Probe(string name, List<string> log)
            {
                _name = name;
                _log = log;
            }

            public override BattleActionType Type => BattleActionType.Trigger;

            public override void Execute(BattleContext context)
            {
                _log.Add(_name);
                OnExecute?.Invoke(context);
            }

            public override string ToString() => _name;
        }

        [Test]
        public void FlushOrder_DeathBeforeTrigger_AndDeathAfterEachTrigger()
        {
            var ctx = new BattleContext(1);
            var log = new List<string>();
            var m1 = new Probe("M1", log);
            var m2 = new Probe("M2", log);
            var t1 = new Probe("T1", log);
            var t2 = new Probe("T2", log);
            var d1 = new Probe("D1", log);
            var d2 = new Probe("D2", log);
            m1.OnExecute = c =>
            {
                c.Queue.EnqueueTrigger(t1);
                c.Queue.EnqueueTrigger(t2);
                c.Queue.EnqueueDeath(d1);
            };
            t1.OnExecute = c => c.Queue.EnqueueDeath(d2);
            ctx.Queue.EnqueueMain(m1);
            ctx.Queue.EnqueueMain(m2);

            ctx.Queue.Process();

            // `06` §9.2: Main 1회 → Death → Trigger(1건마다 Death 재-Flush) → 다음 Main
            CollectionAssert.AreEqual(new[] { "M1", "D1", "T1", "D2", "T2", "M2" }, log);
        }

        [Test]
        public void CancelledActionDoesNotExecute()
        {
            var ctx = new BattleContext(1);
            var log = new List<string>();
            var a = new Probe("A", log);
            a.Cancel();
            ctx.Queue.EnqueueMain(a);
            ctx.Queue.Process();
            CollectionAssert.IsEmpty(log);
        }

        [Test]
        public void InfiniteTriggerLoopStopsWithEmergency()
        {
            var ctx = new BattleContext(1);
            var log = new List<string>();
            Probe loop = null;
            loop = new Probe("L", log) { OnExecute = c => c.Queue.EnqueueTrigger(new Probe("L", log) { OnExecute = loop.OnExecute }) };
            loop.OnExecute = c => c.Queue.EnqueueTrigger(new Probe("L", log) { OnExecute = loop.OnExecute });
            var start = new Probe("M", log) { OnExecute = c => c.Queue.EnqueueTrigger(loop) };
            ctx.Queue.EnqueueMain(start);

            ctx.Queue.Process();

            Assert.IsTrue(ctx.Queue.EmergencyStopped);
            Assert.LessOrEqual(log.Count, 1 + BattleLimits.MaxTriggerIterationsPerFlush);
            Assert.AreEqual(BattleOutcome.EmergencyStopped, ctx.EvaluateOutcome(playerHp: 50, livingEnemies: 1));
        }

        [Test]
        public void LongBattle_ManyActionsOverTime_IsNotAnEmergency()
        {
            // MaxQueueCount(500)는 한 번에 쌓인 수의 한도다. 전투 전체 누적이 500을 넘어도 정상이다 (`06` §9.5)
            var ctx = new BattleContext(1);
            var log = new List<string>();
            for (int turn = 0; turn < 30; turn++)
            {
                for (int i = 0; i < 30; i++) ctx.Queue.EnqueueMain(new Probe("a", log));
                ctx.Queue.Process();
            }
            Assert.IsFalse(ctx.Queue.EmergencyStopped);
            Assert.AreEqual(900, log.Count);
        }

        [Test]
        public void TooManyQueuedAtOnce_IsAnEmergency()
        {
            var ctx = new BattleContext(1);
            var log = new List<string>();
            for (int i = 0; i < BattleLimits.MaxQueueCount + 1; i++) ctx.Queue.EnqueueMain(new Probe("a", log));
            Assert.IsTrue(ctx.Queue.EmergencyStopped);
        }

        [Test]
        public void TriggerDepthOverLimitIsAnEmergencyStop()
        {
            // IMP-005 개정 (RD05-B04): 깊이 33은 해당 트리거만 버리고 계속하지 않고 비상 중단한다. (이전: 버림 후 정상 계속)
            var ok = new BattleContext(1);
            Assert.IsTrue(ok.Queue.EnqueueTrigger(new Probe("d32", new List<string>()) { TriggerDepth = BattleLimits.MaxTriggerDepth }));
            Assert.IsFalse(ok.Queue.EmergencyStopped);

            var ctx = new BattleContext(1);
            var log = new List<string>();
            var deep = new Probe("deep", log) { TriggerDepth = BattleLimits.MaxTriggerDepth + 1 };
            Assert.IsFalse(ctx.Queue.EnqueueTrigger(deep));
            Assert.IsTrue(ctx.Queue.EmergencyStopped);
            Assert.AreEqual(0, ctx.Queue.TriggerCount);
            Assert.AreEqual(0, ctx.Queue.PendingCount);
            ctx.Queue.Process();
            CollectionAssert.IsEmpty(log, "깊이 33 트리거와 이후 행동은 실행되지 않는다");
        }

        [Test]
        public void CORE_01_TenTurnsBasicAttackKeepsStateConsistent()
        {
            var ctx = new BattleContext(1234);
            int enemyHp = 200;
            int executed = 0;
            for (int turn = 1; turn <= 10; turn++)
            {
                ctx.BeginTurn();
                Assert.AreEqual(turn, ctx.Turn);
                ctx.State = BattleState.Resolving;
                var attack = new Probe("attack", new List<string>())
                {
                    OnExecute = c =>
                    {
                        enemyHp = DamageCalculator.ApplyToShieldAndHp(
                            DamageCalculator.AttackDamage(new DamageRequest { BaseDamage = 8, TargetDef = 2 }), 0, enemyHp).hp;
                        executed++;
                    }
                };
                ctx.Queue.EnqueueMain(attack);
                ctx.Queue.Process();
                Assert.AreEqual(0, ctx.Queue.MainCount + ctx.Queue.TriggerCount + ctx.Queue.DeathCount, "turn " + turn);
                ctx.State = BattleState.TurnEnd;
                Assert.AreEqual(BattleOutcome.None, ctx.EvaluateOutcome(playerHp: 50, livingEnemies: 1), "turn " + turn);
            }
            Assert.AreEqual(10, executed);
            Assert.AreEqual(200 - 10 * 6, enemyHp);
        }

        [Test]
        public void CORE_04_Turn30EndWithoutWin_Continues_NoForcedDefeat()
        {
            // IMP-011: RP-06 F26 / RD05-L01 — 30턴 강제 패배 제거.
            // 변경 전: TurnEnd에서 Turn>=30이면 Defeat. 변경 후: 라운드 수만으로 승패 없음.
            var ctx = new BattleContext(1);
            for (int i = 0; i < 29; i++)
            {
                ctx.BeginTurn();
                ctx.State = BattleState.TurnEnd;
                Assert.AreEqual(BattleOutcome.None, ctx.EvaluateOutcome(50, 1), "turn " + ctx.Turn);
            }
            ctx.BeginTurn();
            Assert.AreEqual(30, ctx.Turn);
            ctx.State = BattleState.EnemyPhase;
            Assert.AreEqual(BattleOutcome.None, ctx.EvaluateOutcome(50, 1), "30턴 도중에는 아직 진행");
            ctx.State = BattleState.TurnEnd;
            Assert.AreEqual(BattleOutcome.None, ctx.EvaluateOutcome(50, 1), "30턴 종료도 강제 패배 아님");
            Assert.AreNotEqual(BattleState.End, ctx.State);
        }

        [Test]
        public void VictoryAndDefeat()
        {
            var win = new BattleContext(1);
            win.BeginTurn();
            Assert.AreEqual(BattleOutcome.Victory, win.EvaluateOutcome(10, 0));

            var lose = new BattleContext(1);
            lose.BeginTurn();
            Assert.AreEqual(BattleOutcome.Defeat, lose.EvaluateOutcome(0, 2));

            var both = new BattleContext(1);
            both.BeginTurn();
            Assert.AreEqual(BattleOutcome.Defeat, both.EvaluateOutcome(0, 0), "동시에 0이면 패배");
        }
    }
}
