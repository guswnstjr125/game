using System;
using System.Collections.Generic;
using System.Linq;
using DarkLegion.Core;
using NUnit.Framework;

namespace DarkLegion.Tests.EditMode
{
    /// <summary>
    /// IMP-004 TriggerBus 및 Flush 검증 (`RD-05` §9.3~§9.4 `RD05-X07`~`X12`, §10.4 `RD05-F07`~`F12`, `RD05-B01`~`B03`, `RD05-E06`).
    /// 범위 밖: MaxExecutePerProcess·중첩 Process 합산·MaxTriggerDepth 비상 중단 정책(IMP-005), 충원(IMP-015), 유물 출처 순서(RD-17).
    /// T5-28/30/56/60/61은 "공통 계약 픽스처" 수준이다. 실제 공격·반격·충원 통합은 후속 IMP가 필요하다.
    /// </summary>
    [Category("Stage1")]
    public class TriggerBusFlushTests
    {
        private static BattleContext NewCtx() => new BattleContext(7) { DataVersion = "RD18-V1.0" };

        private static RuntimeEnemy NewEnemy(BattleContext ctx, string id)
        {
            var e = new RuntimeEnemy(id, "ENEMY_TEST", 10, 1, 0, false);
            ctx.Ids.RegisterUnit(e, BattleEntityOrigin.EnemySpawn);
            return e;
        }

        private static void Kill(RuntimeUnit u) =>
            typeof(RuntimeUnit).GetMethod("MarkDead", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).Invoke(u, null);

        private static EffectAction Probe(List<string> log, string name, Action<BattleContext> then = null) =>
            new EffectAction(BattleActionType.Trigger, name, c => { log.Add(name); then?.Invoke(c); });

        private static TriggerSubscription Sub(BattleContext ctx, TriggerEventKind kind, TriggerEffectClass cls,
            RuntimeUnit source, List<string> log, string name, Action<BattleContext> then = null) =>
            ctx.Triggers.Register(kind, cls, source, (c, info) => Probe(log, name, then));

        private static TriggerEventInfo Died(RuntimeUnit dead, RuntimeUnit killer = null, bool killerSameBundle = false) =>
            new TriggerEventInfo(TriggerEventKind.UnitDied, dead) { Killer = killer, KillerDiedInSameBundle = killerSameBundle };

        // ---------- A. 등록·해제·중복 계약 ----------

        [Test]
        public void RegisterUnregisterReRegister_ReleasedNeverFires_ReRegisterIsNewSubscription()
        {
            var ctx = NewCtx(); var log = new List<string>();
            var a = NewEnemy(ctx, "A");
            var s1 = Sub(ctx, TriggerEventKind.UnitDied, TriggerEffectClass.Other, a, log, "s1");
            Assert.IsTrue(s1.IsActive);
            Assert.IsTrue(ctx.Triggers.Unregister(s1));
            Assert.IsFalse(s1.IsActive);
            Assert.IsFalse(ctx.Triggers.Unregister(s1), "이미 해제된 구독의 재해제는 false");

            var dead = NewEnemy(ctx, "D"); Kill(dead);
            ctx.Triggers.Dispatch(ctx, Died(dead));
            ctx.Queue.Process();
            CollectionAssert.IsEmpty(log, "해제된 구독자는 발동하지 않는다");

            var s2 = Sub(ctx, TriggerEventKind.UnitDied, TriggerEffectClass.Other, a, log, "s2");
            Assert.AreNotSame(s1, s2);
            ctx.Triggers.Dispatch(ctx, Died(dead));
            ctx.Queue.Process();
            CollectionAssert.AreEqual(new[] { "s2" }, log);
        }

        [Test]
        public void NoDedupeBeyondIdentity_TwoRegistrationsOfSameHandlerBothFire_OrderIsRegistrationOrdinalWithinSource()
        {
            // 공식 문서에는 구독 중복 제거 규칙이 없다. 새 정책을 만들지 않고 "구독 객체 동일성"만 계약으로 둔다.
            var ctx = NewCtx(); var log = new List<string>();
            var a = NewEnemy(ctx, "A"); var d = NewEnemy(ctx, "D"); Kill(d);
            Func<BattleContext, TriggerEventInfo, BattleAction> h = (c, i) => Probe(log, "h");
            ctx.Triggers.Register(TriggerEventKind.UnitDied, TriggerEffectClass.Other, a, h);
            ctx.Triggers.Register(TriggerEventKind.UnitDied, TriggerEffectClass.Other, a, h);
            ctx.Triggers.Dispatch(ctx, Died(d)); ctx.Queue.Process();
            CollectionAssert.AreEqual(new[] { "h", "h" }, log);
        }

        [Test]
        public void ReleasedDuringDispatchByEarlierEffect_LaterSubscriberDoesNotFire()
        {
            var ctx = NewCtx(); var log = new List<string>();
            var a = NewEnemy(ctx, "A"); var b = NewEnemy(ctx, "B"); var d = NewEnemy(ctx, "D"); Kill(d);
            TriggerSubscription sb = null;
            ctx.Triggers.Register(TriggerEventKind.UnitDied, TriggerEffectClass.Other, a, (c, i) => { c.Triggers.Unregister(sb); return Probe(log, "a"); });
            sb = Sub(ctx, TriggerEventKind.UnitDied, TriggerEffectClass.Other, b, log, "b");
            ctx.Triggers.Dispatch(ctx, Died(d)); ctx.Queue.Process();
            CollectionAssert.AreEqual(new[] { "a" }, log);
        }

        [Test]
        public void Subscription_FromOtherBattleSession_IsRejected_AndContextsAreIsolated()
        {
            var ctx1 = NewCtx(); var ctx2 = NewCtx(); var log = new List<string>();
            typeof(BattleContext).GetProperty("Ids").GetSetMethod(true).Invoke(ctx2, new object[] { BattleIdRegistry.CreateStandalone("OTHER-RUN", 2) });
            var foreign = NewEnemy(ctx2, "F");
            Assert.Throws<InvalidOperationException>(() =>
                ctx1.Triggers.Register(TriggerEventKind.UnitDied, TriggerEffectClass.Other, foreign, (c, i) => null));
            var a = NewEnemy(ctx1, "A"); var d = NewEnemy(ctx1, "D"); Kill(d);
            Sub(ctx1, TriggerEventKind.UnitDied, TriggerEffectClass.Other, a, log, "ctx1");
            var d2 = NewEnemy(ctx2, "D2"); Kill(d2);
            ctx2.Triggers.Dispatch(ctx2, Died(d2)); ctx2.Queue.Process();
            CollectionAssert.IsEmpty(log, "다른 전투 세션의 사건은 이 구독자에게 전달되지 않는다");
        }

        [Test]
        public void Subscriber_OnlyEnqueues_NoStateChangeBeforeQueueProcess()
        {
            var ctx = NewCtx(); var log = new List<string>();
            var a = NewEnemy(ctx, "A"); var d = NewEnemy(ctx, "D"); Kill(d);
            Sub(ctx, TriggerEventKind.UnitDied, TriggerEffectClass.Other, a, log, "x");
            ctx.Triggers.Dispatch(ctx, Died(d));
            CollectionAssert.IsEmpty(log);
            Assert.AreEqual(1, ctx.Queue.TriggerCount);
        }

        // ---------- B. 결정적 순서 (T5-30, E06) ----------

        [Test]
        public void T5_30_TwoAlliedEffectsOnSameDeath_AppearanceOrder_ReversedSubscriptionSameResult()
        {
            foreach (bool reversed in new[] { false, true })
            {
                var ctx = NewCtx(); var log = new List<string>();
                var first = NewEnemy(ctx, "Z_first");   // 문자열 정렬로는 뒤, 등장 순서로는 앞
                var second = NewEnemy(ctx, "A_second");
                var dead = NewEnemy(ctx, "D"); Kill(dead);
                if (!reversed)
                {
                    Sub(ctx, TriggerEventKind.UnitDied, TriggerEffectClass.Other, first, log, "first");
                    Sub(ctx, TriggerEventKind.UnitDied, TriggerEffectClass.Other, second, log, "second");
                }
                else
                {
                    Sub(ctx, TriggerEventKind.UnitDied, TriggerEffectClass.Other, second, log, "second");
                    Sub(ctx, TriggerEventKind.UnitDied, TriggerEffectClass.Other, first, log, "first");
                }
                ctx.Triggers.Dispatch(ctx, Died(dead)); ctx.Queue.Process();
                CollectionAssert.AreEqual(new[] { "first", "second" }, log, $"reversed={reversed}");
            }
        }

        [Test]
        public void AppearanceOrder_IsIndependentOfSlotAndEntityIssuanceIsTheBasis()
        {
            var ctx = NewCtx(); var log = new List<string>();
            var early = NewEnemy(ctx, "early"); var late = NewEnemy(ctx, "late");
            late.PositionDefBonus = 0; early.PositionDefBonus = 99; // 칸/위치 값은 순서에 영향 없음
            var dead = NewEnemy(ctx, "D"); Kill(dead);
            Sub(ctx, TriggerEventKind.UnitDied, TriggerEffectClass.Other, late, log, "late");
            Sub(ctx, TriggerEventKind.UnitDied, TriggerEffectClass.Other, early, log, "early");
            ctx.Triggers.Dispatch(ctx, Died(dead)); ctx.Queue.Process();
            CollectionAssert.AreEqual(new[] { "early", "late" }, log);
        }

        [Test]
        public void SameDeath_KillThenDeathThenOther_RegardlessOfRegistrationOrder()
        {
            var ctx = NewCtx(); var log = new List<string>();
            var ally = NewEnemy(ctx, "ally"); var killer = NewEnemy(ctx, "killer"); var dead = NewEnemy(ctx, "dead");
            Sub(ctx, TriggerEventKind.UnitDied, TriggerEffectClass.Other, ally, log, "other");
            Sub(ctx, TriggerEventKind.UnitDied, TriggerEffectClass.Death, dead, log, "death");
            Sub(ctx, TriggerEventKind.UnitDied, TriggerEffectClass.Kill, killer, log, "kill");
            ctx.Queue.EnqueueMain(new DamageAction { Source = killer, Target = dead, BaseDamage = 10, IgnoreDefense = true });
            ctx.Queue.Process();
            CollectionAssert.AreEqual(new[] { "kill", "death", "other" }, log);
        }

        [Test]
        public void NonEntitySource_OrderedAfterEntitySources_ByRegistrationOrdinal_Deterministic()
        {
            // 비개체 출처(유물 등)의 상대 순서는 RD-17이 정한다. 여기서는 개체 뒤, 등록 순번으로만 고정한다.
            var ctx = NewCtx(); var log = new List<string>();
            var a = NewEnemy(ctx, "A"); var d = NewEnemy(ctx, "D"); Kill(d);
            Sub(ctx, TriggerEventKind.UnitDied, TriggerEffectClass.Other, null, log, "relic1");
            Sub(ctx, TriggerEventKind.UnitDied, TriggerEffectClass.Other, a, log, "entity");
            Sub(ctx, TriggerEventKind.UnitDied, TriggerEffectClass.Other, null, log, "relic2");
            ctx.Triggers.Dispatch(ctx, Died(d)); ctx.Queue.Process();
            CollectionAssert.AreEqual(new[] { "entity", "relic1", "relic2" }, log);
        }

        [Test]
        public void TriggerQueue_Fifo_PendingFirst_NewAppended_DeathDrainedAfterEachTrigger_T5_56()
        {
            var ctx = NewCtx(); var log = new List<string>();
            var watcher = NewEnemy(ctx, "W"); var victim = NewEnemy(ctx, "V");
            Sub(ctx, TriggerEventKind.UnitDied, TriggerEffectClass.Other, watcher, log, "deathWatcher");
            var release = new EffectAction(BattleActionType.Death, "release", c =>
            {
                log.Add("release");
                Kill(victim);
                c.Triggers.Dispatch(c, Died(victim));
            });
            ctx.Queue.EnqueueTrigger(Probe(log, "t1", c => c.Queue.EnqueueDeath(release)));
            ctx.Queue.EnqueueTrigger(Probe(log, "t2"));
            ctx.Queue.Process();
            CollectionAssert.AreEqual(new[] { "t1", "release", "t2", "deathWatcher" }, log);
        }

        [Test]
        public void DerivedMain_FromTrigger_AppendsToMain_TailFlushStillReprocesses()
        {
            var ctx = NewCtx(); var log = new List<string>();
            var a = NewEnemy(ctx, "A"); var d = NewEnemy(ctx, "D"); Kill(d);
            ctx.Triggers.Register(TriggerEventKind.UnitDied, TriggerEffectClass.Other, a,
                (c, i) => Probe(log, "t", cc => cc.Queue.EnqueueMain(Probe(log, "mainDerived", c3 => c3.Queue.EnqueueTrigger(Probe(log, "tAfter"))))));
            ctx.Triggers.Dispatch(ctx, Died(d)); ctx.Queue.Process();
            CollectionAssert.AreEqual(new[] { "t", "mainDerived", "tAfter" }, log);
            Assert.IsFalse(ctx.Queue.HasPendingActions);
        }

        // ---------- C. 자격·취소·깊이·사건 연결 ----------

        [Test]
        public void RegistrationQualification_DeadOtherSourceAndPriorBundleKillerAreNotRegistered()
        {
            var ctx = NewCtx(); var log = new List<string>();
            var deadWatcher = NewEnemy(ctx, "dw"); Kill(deadWatcher);
            var deadKiller = NewEnemy(ctx, "dk"); Kill(deadKiller);
            var dead = NewEnemy(ctx, "d"); Kill(dead);
            Sub(ctx, TriggerEventKind.UnitDied, TriggerEffectClass.Other, deadWatcher, log, "deadWatcher");
            Sub(ctx, TriggerEventKind.UnitDied, TriggerEffectClass.Kill, deadKiller, log, "deadKiller");
            int n = ctx.Triggers.Dispatch(ctx, Died(dead, deadKiller, killerSameBundle: false));
            Assert.AreEqual(0, n);
            Assert.AreEqual(0, ctx.Queue.TriggerCount);
        }

        [Test]
        public void KillEffect_KillerDiedSameBundle_Executes_DeathEffectOfDeadSource_Executes()
        {
            var ctx = NewCtx(); var log = new List<string>();
            var killer = NewEnemy(ctx, "k"); var dead = NewEnemy(ctx, "d");
            Sub(ctx, TriggerEventKind.UnitDied, TriggerEffectClass.Kill, killer, log, "kill");
            Sub(ctx, TriggerEventKind.UnitDied, TriggerEffectClass.Death, dead, log, "death");
            // FIX-014-03: 실제 동일 피해 묶음(DamageGroupAction)으로 동시 사망 확정 및 DeathRecord 생성
            ctx.Queue.EnqueueMain(new DamageGroupAction(new[]
            {
                new DamageGroupHit { Source = killer, Target = dead, BaseDamage = 10, IgnoreDefense = true },
                new DamageGroupHit { Source = dead, Target = killer, BaseDamage = 10, IgnoreDefense = true }
            }));
            ctx.Queue.Process();
            CollectionAssert.AreEqual(new[] { "kill", "death" }, log);
        }

        [Test]
        public void T5_60_KillEffectPending_SourceDiesBeforeExecution_NotExecuted_CancelledDiagnostic_AppliedStateKept()
        {
            var ctx = NewCtx(); var log = new List<string>();
            var killer = NewEnemy(ctx, "k"); var dead = NewEnemy(ctx, "d"); Kill(dead);
            int hpBefore = killer.CurrentHP;
            ctx.Events.BeginJudgment(new JudgmentInputRecord("Test"), ctx.DataVersion);
            Sub(ctx, TriggerEventKind.UnitDied, TriggerEffectClass.Kill, killer, log, "kill");
            ctx.Triggers.Dispatch(ctx, Died(dead, killer));
            // 처치 뒤 실행 전에 다른 묶음에서 사망 (RD05-X11)
            ctx.Queue.EnqueueMain(Probe(log, "otherBundle", c => Kill(killer)));
            // Main이 먼저 돈다 → 처치자 사망 → Trigger 실행 시 자격 상실
            ctx.Queue.Process();
            var batch = ctx.Events.SettleJudgment(JudgmentResultCode.Ok);
            CollectionAssert.AreEqual(new[] { "otherBundle" }, log);
            Assert.IsTrue(batch.Events.Any(e => e.Kind == BattleEventKind.Diagnostic && e.DetailCode.StartsWith("Cancelled:")));
            Assert.AreEqual(hpBefore, killer.CurrentHP, "이미 적용된 상태는 되돌리지 않는다");
        }

        [Test]
        public void T5_61_DeadAttackersOnAttackEffectAndDeadTargetsReflect_NotExecuted_Diagnostics_DamageKept()
        {
            // 공통 계약 픽스처: 실제 반격 사망 흐름(IMP-008/009 이후)은 통합 테스트가 필요하다.
            var ctx = NewCtx(); var log = new List<string>();
            var attacker = NewEnemy(ctx, "atk"); var target = NewEnemy(ctx, "tgt");
            ctx.Events.BeginJudgment(new JudgmentInputRecord("Test"), ctx.DataVersion);
            Sub(ctx, TriggerEventKind.EnemyAttackHit, TriggerEffectClass.Other, attacker, log, "onAttack");
            Sub(ctx, TriggerEventKind.EnemyAttackHit, TriggerEffectClass.Other, target, log, "reflect");
            ctx.Triggers.Dispatch(ctx, new TriggerEventInfo(TriggerEventKind.EnemyAttackHit, target) { Actor = attacker });
            attacker.CurrentHP -= 3; target.CurrentHP -= 4; // B1·B2 피해 적용 완료
            Kill(attacker); Kill(target);
            ctx.Queue.Process();
            var batch = ctx.Events.SettleJudgment(JudgmentResultCode.Ok);
            CollectionAssert.IsEmpty(log);
            Assert.AreEqual(2, batch.Events.Count(e => e.Kind == BattleEventKind.Diagnostic && e.DetailCode.StartsWith("Cancelled:")));
            Assert.AreEqual(7, attacker.CurrentHP); Assert.AreEqual(6, target.CurrentHP);
        }

        [Test]
        public void T5_28_DeathEffectChain_DepthPlusOne_CauseAndSourceLinked()
        {
            var ctx = NewCtx(); var log = new List<string>();
            var d1 = NewEnemy(ctx, "d1"); var d2 = NewEnemy(ctx, "d2");
            var depths = new List<int>();
            ctx.Events.BeginJudgment(new JudgmentInputRecord("Test"), ctx.DataVersion);
            ctx.Triggers.Register(TriggerEventKind.UnitDied, TriggerEffectClass.Death, d1, (c, i) =>
            {
                var a = Probe(log, "deathEffect1", cc =>
                {
                    depths.Add(cc.Queue.CurrentTriggerDepth);
                    new DamageAction { Source = d1, Target = d2, BaseDamage = 10, IgnoreDefense = true, EventSource = BattleEventSource.Trigger }.Execute(cc);
                });
                return a;
            });
            ctx.Triggers.Register(TriggerEventKind.UnitDied, TriggerEffectClass.Death, d2, (c, i) =>
                Probe(log, "deathEffect2", cc => depths.Add(cc.Queue.CurrentTriggerDepth)));
            ctx.Queue.EnqueueMain(new DamageAction { Target = d1, BaseDamage = 10, IgnoreDefense = true });
            ctx.Queue.Process();
            var batch = ctx.Events.SettleJudgment(JudgmentResultCode.Ok);
            CollectionAssert.AreEqual(new[] { "deathEffect1", "deathEffect2" }, log);
            CollectionAssert.AreEqual(new[] { 1, 2 }, depths);
            var executed = batch.Events.Where(e => e.Kind == BattleEventKind.ActionExecuted).ToList();
            Assert.AreEqual(2, executed.Count);
            Assert.IsTrue(batch.Events.All(e => e.Sequence >= 1));
            Assert.AreEqual(executed[0].RootSequence, executed[1].RootSequence, "후속 효과의 근원 연결이 유지된다");
            Assert.IsTrue(JudgmentRecorder.VerifyBatchIntegrity(batch).IsValid);
        }

        // ---------- D. 한도 ----------

        private static int RunChain(BattleContext ctx, int length, List<string> log = null)
        {
            int executed = 0;
            Action<BattleContext> next = null;
            int i = 0;
            next = c => { executed++; if (++i < length) c.Queue.EnqueueTrigger(Probe(log ?? new List<string>(), "t" + i, next)); };
            ctx.Queue.EnqueueTrigger(Probe(log ?? new List<string>(), "t0", next));
            ctx.Queue.Process();
            return executed;
        }

        [Test]
        public void Flush_20Triggers_Ok_21stAttemptEmergencyStopsAndIsNotExecuted()
        {
            var ok = NewCtx();
            Assert.AreEqual(20, RunChain(ok, 20));
            Assert.IsFalse(ok.Queue.EmergencyStopped);

            var over = NewCtx();
            Assert.AreEqual(20, RunChain(over, 21), "21번째는 실행되지 않는다");
            Assert.IsTrue(over.Queue.EmergencyStopped);
            Assert.IsFalse(over.Queue.HasPendingActions);
        }

        [Test]
        public void Flush_19Triggers_Ok()
        {
            var ctx = NewCtx();
            Assert.AreEqual(19, RunChain(ctx, 19));
            Assert.IsFalse(ctx.Queue.EmergencyStopped);
        }

        [Test]
        public void Flush_LimitIsPerFlush_NotWholeBattle()
        {
            var ctx = NewCtx();
            Assert.AreEqual(20, RunChain(ctx, 20));
            Assert.AreEqual(20, RunChain(ctx, 20), "다음 Flush는 새로 센다");
            Assert.IsFalse(ctx.Queue.EmergencyStopped);
        }

        [Test]
        public void QueueLimit_499_500_Ok_501stRegistrationEmergencyStops_MixedQueues_CleanState()
        {
            var ctx = NewCtx(); var log = new List<string>();
            for (int i = 0; i < 499; i++) Assert.IsTrue(ctx.Queue.EnqueueTrigger(Probe(log, "t")));
            Assert.AreEqual(499, ctx.Queue.PendingCount);
            Assert.IsTrue(ctx.Queue.EnqueueTrigger(Probe(log, "t500")));
            Assert.AreEqual(500, ctx.Queue.PendingCount);
            Assert.IsFalse(ctx.Queue.EmergencyStopped);
            Assert.IsFalse(ctx.Queue.EnqueueTrigger(Probe(log, "t501")), "거부된 등록은 true를 돌려주면 안 된다");
            Assert.IsTrue(ctx.Queue.EmergencyStopped);
            Assert.AreEqual(0, ctx.Queue.PendingCount);
            Assert.AreEqual(500, ctx.Queue.TotalEnqueued, "거부된 등록은 누적에 세지 않는다");

            var mixed = NewCtx();
            for (int i = 0; i < 200; i++) mixed.Queue.EnqueueMain(Probe(log, "m"));
            for (int i = 0; i < 150; i++) mixed.Queue.EnqueueDeath(Probe(log, "d"));
            for (int i = 0; i < 150; i++) Assert.IsTrue(mixed.Queue.EnqueueTrigger(Probe(log, "t")));
            Assert.IsFalse(mixed.Queue.EmergencyStopped);
            mixed.Queue.EnqueueMain(Probe(log, "m501"));
            Assert.IsTrue(mixed.Queue.EmergencyStopped);
            Assert.AreEqual(0, mixed.Queue.MainCount + mixed.Queue.DeathCount + mixed.Queue.TriggerCount);
        }

        [Test]
        public void QueueLimit_IsSimultaneousPending_NotCumulative()
        {
            var ctx = NewCtx(); var log = new List<string>();
            for (int round = 0; round < 3; round++)
            {
                for (int i = 0; i < 400; i++) ctx.Queue.EnqueueMain(Probe(log, "m"));
                ctx.Queue.Process();
            }
            Assert.IsFalse(ctx.Queue.EmergencyStopped);
            Assert.AreEqual(1200, ctx.Queue.TotalEnqueued);
        }

        // ---------- 레거시 호출부 호환 ----------

        [Test]
        public void LegacyEvents_StillRaise_AndRegistryDispatchRunsAfterLegacySubscribers()
        {
            var ctx = NewCtx(); var log = new List<string>();
            var u = NewEnemy(ctx, "u"); var watcher = NewEnemy(ctx, "w");
            ctx.Triggers.UnitDied += (c, unit, sac) => c.Queue.EnqueueTrigger(Probe(log, "legacy"));
            Sub(ctx, TriggerEventKind.UnitDied, TriggerEffectClass.Other, watcher, log, "registry");
            Kill(u);
            typeof(TriggerBus).GetMethod("RaiseUnitDied", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).Invoke(ctx.Triggers, new object[] { ctx, u, false });
            ctx.Queue.Process();
            CollectionAssert.AreEqual(new[] { "legacy", "registry" }, log);
        }

        // ---------- PM 검수 보완 FIX-004-01~03 ----------

        [Test]
        public void Fix01_Unregister_FromOtherBus_IsRejected_StateUnchanged_OwnUnregisterAndNoDedupePreserved()
        {
            var ctx1 = NewCtx(); var ctx2 = NewCtx(); var log = new List<string>();
            var a = NewEnemy(ctx1, "A");
            var s1 = Sub(ctx1, TriggerEventKind.UnitDied, TriggerEffectClass.Other, a, log, "s1");
            Assert.AreEqual(1, ctx1.Triggers.ActiveSubscriptionCount);
            Assert.IsFalse(ctx2.Triggers.Unregister(s1), "다른 버스가 발급한 구독은 해제할 수 없다");
            Assert.IsTrue(s1.IsActive);
            Assert.AreEqual(1, ctx1.Triggers.ActiveSubscriptionCount);
            Assert.AreEqual(0, ctx2.Triggers.ActiveSubscriptionCount);
            Assert.IsTrue(ctx1.Triggers.Unregister(s1));
            Assert.IsFalse(s1.IsActive);
            Assert.AreEqual(0, ctx1.Triggers.ActiveSubscriptionCount);
            Assert.IsFalse(ctx1.Triggers.Unregister(s1), "재해제 계약 유지");
            Func<BattleContext, TriggerEventInfo, BattleAction> h = (c, i) => null;
            ctx1.Triggers.Register(TriggerEventKind.UnitDied, TriggerEffectClass.Other, a, h);
            ctx1.Triggers.Register(TriggerEventKind.UnitDied, TriggerEffectClass.Other, a, h);
            Assert.AreEqual(2, ctx1.Triggers.ActiveSubscriptionCount);
        }

        [Test]
        public void Fix02_Dispatch_WithForeignContext_IsRejected_NoHandlerNoEnqueue_NormalDispatchWorks()
        {
            var ctx1 = NewCtx(); var ctx2 = NewCtx(); var log = new List<string>();
            var a = NewEnemy(ctx1, "A"); var d = NewEnemy(ctx1, "D"); Kill(d);
            int handlerCalls = 0;
            ctx1.Triggers.Register(TriggerEventKind.UnitDied, TriggerEffectClass.Other, a, (c, i) => { handlerCalls++; return Probe(log, "x"); });
            Assert.Throws<InvalidOperationException>(() => ctx1.Triggers.Dispatch(ctx2, Died(d)));
            Assert.AreEqual(0, handlerCalls);
            Assert.AreEqual(0, ctx1.Queue.PendingCount);
            Assert.AreEqual(0, ctx2.Queue.PendingCount);
            Assert.AreEqual(1, ctx1.Triggers.ActiveSubscriptionCount);
            Assert.AreEqual(1, ctx1.Triggers.Dispatch(ctx1, Died(d)));
            ctx1.Queue.Process();
            CollectionAssert.AreEqual(new[] { "x" }, log);
        }

        private static void RunQualification(bool? existing, bool sourceAlive, out bool executed, out bool cancelledDiag, out int hp)
        {
            var ctx = NewCtx(); var log = new List<string>();
            var src = NewEnemy(ctx, "src"); var d = NewEnemy(ctx, "d"); Kill(d);
            ctx.Events.BeginJudgment(new JudgmentInputRecord("Test"), ctx.DataVersion);
            ctx.Triggers.Register(TriggerEventKind.UnitDied, TriggerEffectClass.Other, src, (c, i) =>
            {
                var act = Probe(log, "eff");
                if (existing.HasValue) { bool v = existing.Value; act.ExecutionQualification = cc => v; }
                return act;
            });
            ctx.Triggers.Dispatch(ctx, Died(d));
            src.CurrentHP -= 3; // 이미 적용된 피해
            if (!sourceAlive) Kill(src);
            ctx.Queue.Process();
            var batch = ctx.Events.SettleJudgment(JudgmentResultCode.Ok);
            executed = log.Count == 1;
            cancelledDiag = batch.Events.Any(e => e.Kind == BattleEventKind.Diagnostic && e.DetailCode.StartsWith("Cancelled:"));
            hp = src.CurrentHP;
        }

        [Test]
        public void Fix03_ExistingQualification_IsPreserved_AndCombinedWithSourceQualification()
        {
            bool ex, diag; int hp;
            RunQualification(false, true, out ex, out diag, out hp);
            Assert.IsFalse(ex); Assert.IsTrue(diag); Assert.AreEqual(7, hp);
            RunQualification(true, false, out ex, out diag, out hp);
            Assert.IsFalse(ex); Assert.IsTrue(diag); Assert.AreEqual(7, hp);
            RunQualification(true, true, out ex, out diag, out hp);
            Assert.IsTrue(ex); Assert.IsFalse(diag);
            RunQualification(null, true, out ex, out diag, out hp);
            Assert.IsTrue(ex); Assert.IsFalse(diag);
            RunQualification(null, false, out ex, out diag, out hp);
            Assert.IsFalse(ex); Assert.IsTrue(diag);
        }

        [Test]
        public void Fix04_Register_SourceOwnership_SameDefaultSessionIdDifferentContexts()
        {
            var ctx1 = NewCtx(); var ctx2 = NewCtx();
            Assert.AreEqual(ctx1.SessionId, ctx2.SessionId, "기본 생성 컨텍스트는 같은 세션 ID를 쓴다");
            Func<BattleContext, TriggerEventInfo, BattleAction> h = (c, i) => null;
            var own = NewEnemy(ctx1, "own");
            var foreign = NewEnemy(ctx2, "foreign"); // 같은 세션 ID·같은 순번을 받지만 ctx2의 개체
            Assert.AreEqual(own.EntityId, foreign.EntityId);
            Assert.Throws<InvalidOperationException>(() =>
                ctx1.Triggers.Register(TriggerEventKind.UnitDied, TriggerEffectClass.Other, foreign, h));
            var unissued = new RuntimeEnemy("raw", "ENEMY_TEST", 10, 1, 0, false);
            Assert.Throws<InvalidOperationException>(() =>
                ctx1.Triggers.Register(TriggerEventKind.UnitDied, TriggerEffectClass.Other, unissued, h));
            Assert.AreEqual(0, ctx1.Triggers.ActiveSubscriptionCount, "거부된 등록은 구독을 남기지 않는다");
            Assert.IsTrue(ctx1.Triggers.Register(TriggerEventKind.UnitDied, TriggerEffectClass.Other, own, h).IsActive);
            Assert.IsTrue(ctx1.Triggers.Register(TriggerEventKind.UnitDied, TriggerEffectClass.Other, null, h).IsActive);
            Assert.AreEqual(2, ctx1.Triggers.ActiveSubscriptionCount);
        }
    }
}
