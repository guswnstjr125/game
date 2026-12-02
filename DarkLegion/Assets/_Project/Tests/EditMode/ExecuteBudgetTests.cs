using System.Collections.Generic;
using System.Linq;
using DarkLegion.Core;
using NUnit.Framework;

namespace DarkLegion.Tests.EditMode
{
    /// <summary>
    /// FIX-04 누적 Execute 예산(D-95)과 FIX-02 꼬리 Flush Main 처리(D-91 1A).
    /// 예산은 가장 바깥 Process 1회당 실행 시도 1,000건이다. 취소된 항목도 센다.
    /// 모든 연쇄는 테스트 쪽 가드(Guard)로도 멈춘다. 가드에 닿으면 코어가 멈추지 못했다는 뜻이다.
    /// </summary>
    [Category("Stage1")]
    public class ExecuteBudgetTests
    {
        const int Budget = BattleLimits.MaxExecutePerProcess;
        const int Guard = 20000;

        private sealed class Step : BattleAction
        {
            public System.Action<BattleContext> Body;
            public string Name = "S";
            public override BattleActionType Type => BattleActionType.Trigger;
            public override void Execute(BattleContext context) => Body?.Invoke(context);
            public override string ToString() => Name;
        }

        private int _count;
        private BattleContext _ctx;

        [SetUp]
        public void SetUp()
        {
            _count = 0;
            _ctx = new BattleContext(7);
        }

        Step SelfMain() => new Step { Body = c => { if (++_count < Guard) c.Queue.EnqueueMain(SelfMain()); } };
        Step SelfDeath() => new Step { Body = c => { if (++_count < Guard) c.Queue.EnqueueDeath(SelfDeath()); } };
        Step PingMain() => new Step { Body = c => { if (++_count < Guard) c.Queue.EnqueueDeath(PingDeath()); } };
        Step PingDeath() => new Step { Body = c => { if (++_count < Guard) c.Queue.EnqueueMain(PingMain()); } };
        Step MainToTrigger() => new Step { Body = c => { if (++_count < Guard) c.Queue.EnqueueTrigger(TriggerToMain()); } };
        Step TriggerToMain() => new Step { TriggerDepth = 1, Body = c => { if (++_count < Guard) c.Queue.EnqueueMain(MainToTrigger()); } };

        /// <summary>정확히 n번 실행되는 Main 연쇄. 대기열은 항상 1개다.</summary>
        Step Chain(int n) => new Step { Body = c => { if (++_count < n) c.Queue.EnqueueMain(Chain(n)); } };

        void AssertStoppedAtBudget()
        {
            Assert.IsTrue(_ctx.Queue.EmergencyStopped, "예산 초과는 비상 중단");
            Assert.AreEqual(Budget, _count, "1,000번째까지 실행하고 1,001번째는 실행하지 않는다");
            Assert.AreEqual(0, _ctx.Queue.MainCount + _ctx.Queue.DeathCount + _ctx.Queue.TriggerCount, "대기 액션 폐기");
        }

        // ---------- FIX-04: 비정상 연쇄 차단 ----------

        [Test]
        public void FIX04_MainToMainChain_StopsAtBudget()
        {
            _ctx.Queue.EnqueueMain(SelfMain());
            _ctx.Queue.Process();
            AssertStoppedAtBudget();
        }

        [Test]
        public void FIX04_DeathToDeathChain_StopsAtBudget()
        {
            _ctx.Queue.EnqueueDeath(SelfDeath());
            _ctx.Queue.Process();
            AssertStoppedAtBudget();
        }

        [Test]
        public void FIX04_MainDeathPingPong_StopsAtBudget()
        {
            _ctx.Queue.EnqueueMain(PingMain());
            _ctx.Queue.Process();
            AssertStoppedAtBudget();
        }

        [Test]
        public void FIX04_MainTriggerMainChain_StopsAtBudget()
        {
            // Trigger 반복 한도(Flush당 20)는 Main을 거치면 매번 새로 센다. 예산이 이 순환을 막는다
            _ctx.Queue.EnqueueMain(MainToTrigger());
            _ctx.Queue.Process();
            AssertStoppedAtBudget();
        }

        [Test]
        public void FIX04_EmergencyLogsBudgetReasonAndSeed()
        {
            var log = new List<string>();
            _ctx.Queue.Log += log.Add;
            _ctx.Queue.EnqueueMain(SelfMain());
            _ctx.Queue.Process();
            Assert.That(log.Last(), Does.Contain("EMERGENCY").And.Contain($"execute budget > {Budget}").And.Contain("seed 7"));
        }

        // ---------- FIX-04: 경계 ----------

        [Test]
        public void FIX04_ExactlyBudgetAttempts_IsAllowed()
        {
            _ctx.Queue.EnqueueMain(Chain(Budget));
            _ctx.Queue.Process();
            Assert.IsFalse(_ctx.Queue.EmergencyStopped);
            Assert.AreEqual(Budget, _count);
        }

        [Test]
        public void FIX04_AttemptOverBudget_IsBlockedBeforeExecute()
        {
            bool lastRan = false;
            Step Tail() => new Step { Body = c => { if (++_count < Budget) c.Queue.EnqueueMain(Tail()); else c.Queue.EnqueueMain(new Step { Body = _ => lastRan = true }); } };
            _ctx.Queue.EnqueueMain(Tail());
            _ctx.Queue.Process();
            Assert.IsTrue(_ctx.Queue.EmergencyStopped);
            Assert.AreEqual(Budget, _count);
            Assert.IsFalse(lastRan, "1,001번째 시도의 Execute는 호출되지 않는다");
        }

        [Test]
        public void FIX04_CancelledActionsCountAsAttempts()
        {
            // Feeder는 실행될 때마다 취소된 항목 1건과 다음 Feeder를 쌓는다 (대기열은 2개 이하)
            // 시도 = Feeder 500 + 취소 499 = 999, 마지막 Feeder가 쌓은 실행 Step 1건이 1,000번째
            // 취소를 세지 않으면 실행 Step 뒤에 붙인 Extra까지 통과한다
            int feeders = 0;
            bool lastRan = false, extraRan = false;
            Step Cancelled() { var s = new Step(); s.Cancel(); return s; }
            Step Feeder() => new Step
            {
                Body = c =>
                {
                    feeders++;
                    if (feeders < 500) { c.Queue.EnqueueMain(Cancelled()); c.Queue.EnqueueMain(Feeder()); }
                    else c.Queue.EnqueueMain(new Step { Body = c2 => { lastRan = true; c2.Queue.EnqueueMain(new Step { Body = _ => extraRan = true }); } });
                }
            };
            _ctx.Queue.EnqueueMain(Feeder());
            _ctx.Queue.Process();
            Assert.AreEqual(500, feeders);
            Assert.IsTrue(lastRan, "1,000번째 시도는 실행한다");
            Assert.IsFalse(extraRan, "취소 499건을 포함해 1,001번째 시도는 막힌다");
            Assert.IsTrue(_ctx.Queue.EmergencyStopped);
        }

        [Test]
        public void FIX04_NestedProcess_SharesBudget()
        {
            // 바깥 Main 1건 + 안쪽 Process의 연쇄 999건 = 1,000 허용
            _ctx.Queue.EnqueueMain(new Step { Body = c => { c.Queue.EnqueueMain(Chain(Budget - 1)); c.Queue.Process(); } });
            _ctx.Queue.Process();
            Assert.IsFalse(_ctx.Queue.EmergencyStopped);
            Assert.AreEqual(Budget - 1, _count);
        }

        [Test]
        public void FIX04_NestedProcess_DoesNotResetBudget()
        {
            // 안쪽 Process가 카운터를 0으로 만들면 1,000건 연쇄가 통과한다. 공유하면 1+1,000=1,001번째에서 막힌다
            _ctx.Queue.EnqueueMain(new Step { Body = c => { c.Queue.EnqueueMain(Chain(Budget)); c.Queue.Process(); } });
            _ctx.Queue.Process();
            Assert.IsTrue(_ctx.Queue.EmergencyStopped);
            Assert.AreEqual(Budget - 1, _count);
        }

        [Test]
        public void FIX04_NextIndependentProcess_StartsFresh()
        {
            _ctx.Queue.EnqueueMain(Chain(Budget));
            _ctx.Queue.Process();
            _count = 0;
            _ctx.Queue.EnqueueMain(Chain(Budget));
            _ctx.Queue.Process();
            Assert.IsFalse(_ctx.Queue.EmergencyStopped, "Process마다 새 예산");
            Assert.AreEqual(Budget, _count);
        }

        [Test]
        public void FIX04_BattleTotalOverBudget_IsNotAnEmergency()
        {
            // 전투 전체 누적에는 상한이 없다 (D-95). 30턴 × 턴당 60건 = 1,800건
            for (int turn = 0; turn < 30; turn++)
            {
                for (int i = 0; i < 60; i++) _ctx.Queue.EnqueueMain(new Step { Body = c => _count++ });
                _ctx.Queue.Process();
            }
            Assert.IsFalse(_ctx.Queue.EmergencyStopped);
            Assert.AreEqual(1800, _count);
        }

        [Test]
        public void FIX04_ExistingLimitsStillApplyFirst()
        {
            Assert.AreEqual(500, BattleLimits.MaxQueueCount);
            Assert.AreEqual(20, BattleLimits.MaxTriggerIterationsPerFlush);
            Assert.AreEqual(32, BattleLimits.MaxTriggerDepth);
            // Trigger 자기 순환은 예산보다 먼저 Flush당 20회 한도로 멈춘다
            Step Loop() => new Step { TriggerDepth = 1, Body = c => { _count++; c.Queue.EnqueueTrigger(Loop()); } };
            _ctx.Queue.EnqueueTrigger(Loop());
            _ctx.Queue.Process();
            Assert.IsTrue(_ctx.Queue.EmergencyStopped);
            Assert.AreEqual(BattleLimits.MaxTriggerIterationsPerFlush, _count);
        }

        // ---------- FIX-02: 꼬리 Flush에서 생긴 Main ----------

        [Test]
        public void FIX02_MainCreatedByTailTrigger_IsProcessedInSameProcess()
        {
            bool mainRan = false;
            _ctx.Queue.EnqueueTrigger(new Step { TriggerDepth = 1, Body = c => c.Queue.EnqueueMain(new Step { Body = _ => mainRan = true }) });
            _ctx.Queue.Process();
            Assert.IsTrue(mainRan);
            Assert.AreEqual(0, _ctx.Queue.MainCount + _ctx.Queue.DeathCount + _ctx.Queue.TriggerCount, "남은 액션 없음");
        }

        [Test]
        public void FIX02_ExtraMainChain_KeepsMainDeathTriggerOrder()
        {
            var log = new List<string>();
            Step S(string name, System.Action<BattleContext> body = null, int depth = 0) =>
                new Step { Name = name, TriggerDepth = depth, Body = c => { log.Add(name); body?.Invoke(c); } };
            var d1 = S("D1");
            var t2 = S("T2", c => c.Queue.EnqueueDeath(S("D2")), 1);
            var m2 = S("M2", c => { c.Queue.EnqueueTrigger(t2); c.Queue.EnqueueDeath(d1); });
            var m3 = S("M3");
            var t1 = S("T1", c => { c.Queue.EnqueueMain(m2); c.Queue.EnqueueMain(m3); }, 1);
            _ctx.Queue.EnqueueTrigger(t1);
            _ctx.Queue.Process();
            // 꼬리 Trigger T1 → Main M2 1건 → Death D1 → Trigger T2(→ Death D2) → 다음 Main M3 (`06` §9.2)
            CollectionAssert.AreEqual(new[] { "T1", "M2", "D1", "T2", "D2", "M3" }, log);
            Assert.AreEqual(0, _ctx.Queue.MainCount + _ctx.Queue.DeathCount + _ctx.Queue.TriggerCount);
        }

        [Test]
        public void FIX02_DeathFromTailFlush_CreatingMain_IsProcessed()
        {
            bool mainRan = false;
            _ctx.Queue.EnqueueDeath(new Step { Body = c => c.Queue.EnqueueMain(new Step { Body = _ => mainRan = true }) });
            _ctx.Queue.Process();
            Assert.IsTrue(mainRan);
            Assert.AreEqual(0, _ctx.Queue.MainCount);
        }

        [Test]
        public void FIX02_RepeatedTailFlush_SharesBudgetAndStops()
        {
            // 꼬리에서 시작한 Trigger→Main 순환. 반복마다 예산을 새로 주면 가드까지 간다
            _ctx.Queue.EnqueueTrigger(TriggerToMain());
            _ctx.Queue.Process();
            AssertStoppedAtBudget();
        }

        [Test]
        public void FIX02_LastEnemyKilledByTailMain_IsVictoryAfterProcess()
        {
            var ctx = NewFieldBattle(out var enemy);
            ctx.Queue.EnqueueTrigger(new Step { TriggerDepth = 1, Body = c => c.Queue.EnqueueMain(new DamageAction { Target = enemy, BaseDamage = 50, IgnoreDefense = true }) });
            ctx.Queue.Process();
            Assert.IsTrue(enemy.IsDead, "같은 Process에서 Main까지 끝낸다");
            Assert.AreEqual(BattleOutcome.Victory, ctx.EvaluateOutcome(), "승패는 큐를 다 처리한 뒤 본다");
        }

        [Test]
        public void FIX02_MidWaveKilledByTailMain_AdvancesWaveOnlyAtTurnEnd()
        {
            var ctx = NewFieldBattle(out var enemy);
            var next = new RuntimeEnemy("E2", "ENE_TEST_IDLE", 20, 5, 0, false);
            ctx.QueueWave(next);
            ctx.Queue.EnqueueTrigger(new Step { TriggerDepth = 1, Body = c => c.Queue.EnqueueMain(new DamageAction { Target = enemy, BaseDamage = 50, IgnoreDefense = true }) });
            ctx.Queue.Process();
            Assert.IsTrue(enemy.IsDead);
            Assert.AreEqual(BattleOutcome.None, ctx.EvaluateOutcome(), "중간 Wave는 승리가 아니다");
            Assert.AreEqual(1, ctx.PendingWaveCount, "Wave는 Process 안에서 진행하지 않는다");
            Assert.AreEqual(BattleOutcome.None, ctx.EndTurn());
            Assert.AreEqual(0, ctx.PendingWaveCount, "턴 종료 뒤 다음 Wave (D-72)");
            CollectionAssert.AreEqual(new[] { next }, ctx.Enemies.ToArray());
        }

        // ---------- 비상 중단 뒤 ----------

        [Test]
        public void FIX04_AfterEmergency_NoFurtherExecution_AndOutcomeIsNotDefeatOrVictory()
        {
            var ctx = NewFieldBattle(out _);
            ctx.Queue.EnqueueMain(SelfMain());
            ctx.Queue.Process();
            Assert.IsTrue(ctx.Queue.EmergencyStopped);
            int before = _count;
            ctx.Queue.EnqueueMain(new Step { Body = c => _count++ });
            ctx.Queue.Process();
            Assert.AreEqual(before, _count, "비상 중단 뒤에는 실행하지 않는다");
            Assert.AreEqual(BattleOutcome.EmergencyStopped, ctx.EvaluateOutcome(ctx.Player.CurrentHP, 0), "적이 없어도 승리가 아니다");
            Assert.AreEqual(BattleOutcome.EmergencyStopped, ctx.EvaluateOutcome(0, 1), "HP 0이어도 패배가 아니다");
        }

        [Test]
        public void FIX04_BudgetEmergencyInRealBattle_KeepsCheckpointMetaAndRetry()
        {
            // FIX-05 경로를 예산 초과로 탄다: 저장 쓰기 0, 메타 불변, 정산·보상 없음, 체크포인트 재진입
            var data = StageOneBattleSim.Loaded();
            var files = new MemorySaveFileSystem();
            var store = new SaveFileStore("budget-isolated", files, data);
            var meta = MetaSaveDTO.New();
            meta.MetaSoul = 37;
            Assert.IsTrue(store.SaveMeta(meta));
            string metaPath = System.IO.Path.Combine("budget-isolated", SaveFileStore.MetaFileName);
            string beforeMeta = files.ReadAllText(metaPath);
            var map = RunMapSession.NewNecRun(data, 9, false);
            Assert.IsTrue(store.SaveRun(RunSave.Capture(map.Run, RunSavePhase.BattleEntry)));
            string path = System.IO.Path.Combine("budget-isolated", SaveFileStore.RunFileName);
            string before = files.ReadAllText(path);
            var session = map.EnterBattle();
            session.Context.Queue.EnqueueMain(SelfMain());
            session.Context.Queue.Process();
            Assert.AreEqual(Budget, _count);
            Assert.AreEqual(BattleOutcome.EmergencyStopped, session.Context.EvaluateOutcome());
            var result = map.Result();
            Assert.AreEqual(BattleOutcome.EmergencyStopped, result.Battle);
            Assert.IsFalse(result.CanConfirm, "보상 확정 불가");
            Assert.AreEqual(RunOutcome.InProgress, map.Run.Outcome, "런 패배 아님");
            RunBattle.Finish(map.Run, session.Context);
            Assert.AreEqual(80, map.Run.CurrentHp, "정산하지 않는다");
            Assert.AreEqual(before, files.ReadAllText(path), "저장 파일 불변");
            Assert.AreEqual(beforeMeta, files.ReadAllText(metaPath), "메타 불변");
            var retry = new RunMapSession(RunSave.Restore(store.LoadRun(), data), data).EnterBattle();
            Assert.AreEqual(BattleOutcome.None, retry.Context.Outcome);
            Assert.IsFalse(retry.Context.Queue.EmergencyStopped, "재진입은 새 전투");
        }

        /// <summary>저장 쓰기를 메모리로 받는 파일 시스템 (RunSaveTests와 같은 방식).</summary>
        private sealed class MemorySaveFileSystem : ISaveFileSystem
        {
            readonly Dictionary<string, string> _files = new Dictionary<string, string>();
            public void CreateDirectory(string path) { }
            public bool Exists(string path) => _files.ContainsKey(path);
            public string ReadAllText(string path) => _files[path];
            public void WriteAllText(string path, string contents) => _files[path] = contents;
            public void Move(string source, string destination) { _files[destination] = _files[source]; _files.Remove(source); }
            public void Replace(string source, string destination) { _files[destination] = _files[source]; _files.Remove(source); }
            public void Delete(string path) => _files.Remove(path);
            public string[] GetFiles(string path, string pattern) => _files.Keys.Where(k => k.EndsWith(".tmp", System.StringComparison.Ordinal)).ToArray();
        }

        private static BattleContext NewFieldBattle(out RuntimeEnemy enemy)
        {
            var ctx = new BattleContext(41) { Cards = StageOneCards.Create(), EnemyKits = StageOneEnemies.Create() };
            var deck = Enumerable.Range(0, 12).Select(i => ctx.Cards.Get("NEC_SKL_003").CreateCard(100 + i, false));
            ctx.Player = new RuntimePlayer("P", 80, new RuntimeDeck(deck, ctx.Random));
            enemy = new RuntimeEnemy("E1", "ENE_TEST_IDLE", 4, 5, 0, false);
            ctx.Field.PlaceEnemy(enemy, null, ctx);
            ctx.Queue.Process();
            return ctx;
        }
    }
}
