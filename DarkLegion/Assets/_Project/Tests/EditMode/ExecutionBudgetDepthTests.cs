using System;
using System.Collections.Generic;
using System.Linq;
using DarkLegion.Core;
using NUnit.Framework;

namespace DarkLegion.Tests.EditMode
{
    /// <summary>
    /// IMP-005 실행 예산 및 깊이 제한 (`RD-01` §6.1·§6.2 `RD01-B01`, `RD-05` `RD05-B01`~`B06`·`RD05-F12`·§15, TP-08, `T5-44`·`T5-65`).
    /// 범위 밖(IMP-006): 정상 패배와의 결과 분리, simulation_error, 체크포인트·저장·정산·보상 차단, 입력 차단, EmergencyStopped 해제.
    /// T5-43/45/66은 IMP-006 담당이며 여기서는 Core 비상 중단 계약만 확인한다.
    /// </summary>
    [Category("Stage1")]
    public class ExecutionBudgetDepthTests
    {

        private static BattleContext NewCtx() => new BattleContext(21) { DataVersion = "RD18-V1.0" };

        private static EffectAction Act(BattleActionType type, string name, List<string> log, Action<BattleContext> then = null) =>
            new EffectAction(type, name, c => { log?.Add(name); then?.Invoke(c); });

        /// <summary>Main 연쇄: 매 실행이 다음 Main 1건을 등록한다. 깊이·Flush·큐 한도에 닿지 않는다.</summary>
        private static int MainChain(BattleContext ctx, int length)
        {
            int executed = 0;
            Action<BattleContext> step = null;
            step = c => { executed++; if (executed < length) c.Queue.EnqueueMain(new EffectAction(BattleActionType.Trigger, "m", step)); };
            ctx.Queue.EnqueueMain(new EffectAction(BattleActionType.Trigger, "m", step));
            ctx.Queue.Process();
            return executed;
        }

        private static string CaptureReason(BattleContext ctx, List<string> sink)
        {
            ctx.Queue.Log += m => { if (m.Contains("EMERGENCY")) sink.Add(m); };
            return null;
        }

        // ---------- A. 실행 시도 예산 ----------

        [Test]
        public void T5_44_Attempts_999_1000_Ok_1001stStopsAndIsNotExecuted()
        {
            foreach (int n in new[] { 999, 1000 })
            {
                var ok = NewCtx();
                Assert.AreEqual(n, MainChain(ok, n));
                Assert.IsFalse(ok.Queue.EmergencyStopped, $"{n}번째까지 정상");
                Assert.AreEqual(n, ok.Queue.ExecuteAttempts);
            }
            var over = NewCtx(); var reasons = new List<string>(); CaptureReason(over, reasons);
            Assert.AreEqual(1000, MainChain(over, 1001), "1001번째 행동은 실행하지 않는다");
            Assert.IsTrue(over.Queue.EmergencyStopped);
            Assert.AreEqual(0, over.Queue.PendingCount);
            Assert.AreEqual(1, reasons.Count);
            StringAssert.Contains("execute attempts", reasons[0], "큐·Flush·깊이 한도가 아니라 실행 시도 예산으로 중단되어야 한다");
            Assert.AreEqual(1000, over.Queue.TotalExecuted);
        }

        [Test]
        public void CancelledAttempts_AreCounted_AndTotalExecutedKeepsItsMeaning()
        {
            var ctx = NewCtx();
            for (int i = 0; i < 300; i++) { var c = Act(BattleActionType.Trigger, "x", null); c.Cancel(); ctx.Queue.EnqueueMain(c); }
            int executed = 0; Action<BattleContext> step = null;
            step = c => { executed++; if (executed < 700) c.Queue.EnqueueMain(new EffectAction(BattleActionType.Trigger, "m", step)); };
            ctx.Queue.EnqueueMain(new EffectAction(BattleActionType.Trigger, "m", step));
            ctx.Queue.Process();
            Assert.IsFalse(ctx.Queue.EmergencyStopped, "취소 300 + 실행 700 = 시도 1000");
            Assert.AreEqual(1000, ctx.Queue.ExecuteAttempts);
            Assert.AreEqual(700, ctx.Queue.TotalExecuted, "TotalExecuted는 취소되지 않은 실행 수");

            var over = NewCtx();
            for (int i = 0; i < 300; i++) { var c = Act(BattleActionType.Trigger, "x", null); c.Cancel(); over.Queue.EnqueueMain(c); }
            Assert.AreEqual(700, MainChainFrom(over, 701));
            Assert.IsTrue(over.Queue.EmergencyStopped, "취소 포함 1001번째 시도에서 중단");
        }

        private static int MainChainFrom(BattleContext ctx, int length) => MainChain(ctx, length);

        [Test]
        public void The1001stAttempt_IfCancelled_StillStops()
        {
            var ctx = NewCtx(); int executed = 0; Action<BattleContext> step = null;
            step = c =>
            {
                executed++;
                if (executed < 1000) c.Queue.EnqueueMain(new EffectAction(BattleActionType.Trigger, "m", step));
                else { var last = Act(BattleActionType.Trigger, "cancelled", null); last.Cancel(); c.Queue.EnqueueMain(last); }
            };
            ctx.Queue.EnqueueMain(new EffectAction(BattleActionType.Trigger, "m", step));
            ctx.Queue.Process();
            Assert.AreEqual(1000, executed);
            Assert.IsTrue(ctx.Queue.EmergencyStopped, "취소 대상인 1001번째 시도도 예산을 우회할 수 없다");
        }

        [Test]
        public void MixedMainDeathTrigger_AttemptsAreCounted_TailFlushDerivedMainIncluded()
        {
            foreach (int total in new[] { 1000, 1001 })
            {
                var ctx = NewCtx(); int n = 0; Action<BattleContext> step = null;
                step = c =>
                {
                    n++;
                    if (n >= total - 1) return; // 마지막 1건은 Trigger
                    bool main = n % 2 == 1;
                    if (main) c.Queue.EnqueueDeath(new EffectAction(BattleActionType.Death, "d", step));
                    else c.Queue.EnqueueMain(new EffectAction(BattleActionType.Trigger, "m", step));
                };
                ctx.Queue.EnqueueMain(new EffectAction(BattleActionType.Trigger, "m", c => { step(c); }));
                int triggerRan = 0;
                ctx.Queue.EnqueueTrigger(new EffectAction(BattleActionType.Trigger, "t", _ => triggerRan++));
                ctx.Queue.Process();
                Assert.AreEqual(total == 1000, !ctx.Queue.EmergencyStopped, $"total={total}");
            }
        }

        [Test]
        public void NestedProcess_SharesTheSameBudget_AndDoesNotReset()
        {
            foreach (int inner in new[] { 400, 401 })
            {
                var ctx = NewCtx(); int outer = 0, innerRan = 0; Action<BattleContext> innerStep = null; Action<BattleContext> outerStep = null;
                innerStep = c => { innerRan++; if (innerRan < inner) c.Queue.EnqueueMain(new EffectAction(BattleActionType.Trigger, "i", innerStep)); };
                outerStep = c =>
                {
                    outer++;
                    if (outer < 600) { c.Queue.EnqueueMain(new EffectAction(BattleActionType.Trigger, "o", outerStep)); return; }
                    c.Queue.EnqueueMain(new EffectAction(BattleActionType.Trigger, "i", innerStep));
                    c.Queue.Process(); // 중첩 Process: 600 + inner
                };
                ctx.Queue.EnqueueMain(new EffectAction(BattleActionType.Trigger, "o", outerStep));
                ctx.Queue.Process();
                Assert.AreEqual(inner == 400, !ctx.Queue.EmergencyStopped, $"600+{inner}");
                Assert.IsFalse(ctx.Queue.IsProcessing, "처리 깊이가 복원된다");
            }
        }

        [Test]
        public void OnQueuesDrained_RepeatedRegistration_IsBoundedByTheSameBudget()
        {
            var ctx = NewCtx(); int ran = 0; int callbacks = 0;
            ctx.Queue.EnqueueMain(Act(BattleActionType.Trigger, "start", null, _ => ran++));
            ctx.Queue.Process(c => { callbacks++; c.Queue.EnqueueMain(Act(BattleActionType.Trigger, "again", null, _ => ran++)); });
            Assert.IsTrue(ctx.Queue.EmergencyStopped);
            Assert.AreEqual(1000, ran, "1001번째 행동은 실행되지 않는다");
            Assert.AreEqual(1000, callbacks, "콜백에 독립 예산을 주지 않는다 (소진 단계는 시도를 세지 않고 등록된 행동만 센다)");
        }

        [Test]
        public void NewTopLevelProcess_GetsFreshBudget_ButEmergencyStopIsNeverReleased()
        {
            var ctx = NewCtx();
            Assert.AreEqual(1000, MainChain(ctx, 1000));
            Assert.AreEqual(1000, MainChain(ctx, 1000), "다음 최상위 Process는 새 예산");
            Assert.IsFalse(ctx.Queue.EmergencyStopped);

            var stopped = NewCtx();
            MainChain(stopped, 1001);
            Assert.IsTrue(stopped.Queue.EmergencyStopped);
            int ran = 0;
            stopped.Queue.EnqueueMain(Act(BattleActionType.Trigger, "after", null, _ => ran++));
            stopped.Queue.Process();
            Assert.AreEqual(0, ran, "비상 중단 후 재호출은 아무것도 실행하지 않는다");
            Assert.IsTrue(stopped.Queue.EmergencyStopped, "예산 초기화가 비상 중단을 해제하지 않는다");
            Assert.AreEqual(0, stopped.Queue.PendingCount);
        }

        [Test]
        public void ExceptionInsideAction_DoesNotBreakProcessDepth_AndNextProcessGetsFreshBudget()
        {
            var ctx = NewCtx();
            ctx.Queue.EnqueueMain(Act(BattleActionType.Trigger, "boom", null, _ => throw new InvalidOperationException("x")));
            Assert.Throws<InvalidOperationException>(() => ctx.Queue.Process());
            Assert.IsFalse(ctx.Queue.IsProcessing);
            Assert.AreEqual(1000, MainChain(ctx, 1000));
            Assert.IsFalse(ctx.Queue.EmergencyStopped);
        }

        // ---------- B. 트리거 깊이 ----------

        /// <summary>Trigger → 파생 Main → Trigger … 연쇄. 매 Flush에 Trigger 1건뿐이라 Flush 20·큐·예산에 닿지 않는다.</summary>
        private static List<int> DepthChain(BattleContext ctx, int length, Func<BattleContext, BattleAction, bool> enqueue = null)
        {
            var depths = new List<int>(); int n = 0; Action<BattleContext> trig = null;
            trig = c =>
            {
                depths.Add(c.Queue.CurrentTriggerDepth);
                if (++n >= length) return;
                c.Queue.EnqueueMain(new EffectAction(BattleActionType.Trigger, "m", cc => cc.Queue.EnqueueTrigger(new EffectAction(BattleActionType.Trigger, "t", trig))));
            };
            ctx.Queue.EnqueueTrigger(new EffectAction(BattleActionType.Trigger, "t", trig));
            ctx.Queue.Process();
            return depths;
        }

        [Test]
        public void T5_65_Depth_31_32_AreNormal_FirstTriggerIsDepth1_ChainIncrements()
        {
            foreach (int n in new[] { 31, 32 })
            {
                var ctx = NewCtx();
                var depths = DepthChain(ctx, n);
                CollectionAssert.AreEqual(Enumerable.Range(1, n), depths, "최초 1, 연쇄는 +1");
                Assert.IsFalse(ctx.Queue.EmergencyStopped);
                Assert.IsFalse(ctx.Queue.HasPendingActions, "정상 정착");
            }
        }

        [Test]
        public void Depth33_EmergencyStops_33rdTriggerNotRegisteredOrExecuted_QueuesCleared()
        {
            var ctx = NewCtx(); var reasons = new List<string>(); CaptureReason(ctx, reasons);
            var depths = DepthChain(ctx, 40);
            Assert.AreEqual(32, depths.Count, "깊이 33 트리거는 실행하지 않는다");
            Assert.IsTrue(ctx.Queue.EmergencyStopped);
            Assert.AreEqual(0, ctx.Queue.PendingCount);
            Assert.AreEqual(1, reasons.Count);
            StringAssert.Contains("trigger depth", reasons[0]);
            int after = 0;
            ctx.Queue.EnqueueMain(Act(BattleActionType.Trigger, "after", null, _ => after++)); ctx.Queue.Process();
            Assert.AreEqual(0, after, "이후 정상 행동 처리 금지");
        }

        [Test]
        public void LegacyDirectEnqueue_WithUnsetOrLowDepth_CannotBypassDepthPropagation()
        {
            var ctx = NewCtx(); int ran = 0; var seen = new List<int>();
            Action<BattleContext> step = null;
            step = c =>
            {
                seen.Add(c.Queue.CurrentTriggerDepth); ran++;
                // 낮은 깊이(1)를 명시해도 현재 깊이+1로 올려 받는다
                c.Queue.EnqueueMain(new EffectAction(BattleActionType.Trigger, "m", cc =>
                    cc.Queue.EnqueueTrigger(new EffectAction(BattleActionType.Trigger, "t", step) { TriggerDepth = 1 })));
            };
            ctx.Queue.EnqueueTrigger(new EffectAction(BattleActionType.Trigger, "t", step) { TriggerDepth = 0 });
            ctx.Queue.Process();
            Assert.IsTrue(ctx.Queue.EmergencyStopped);
            Assert.AreEqual(32, ran);
            CollectionAssert.AreEqual(Enumerable.Range(1, 32), seen);
        }

        [Test]
        public void TriggerBusDispatch_DepthIsNotDoubleIncremented_AndOverflowStops()
        {
            var ctx = NewCtx(); var seen = new List<int>();
            var src = new RuntimeEnemy("s", "ENEMY_TEST", 10, 1, 0, false); ctx.Ids.RegisterUnit(src, BattleEntityOrigin.EnemySpawn);
            var dead = new RuntimeEnemy("d", "ENEMY_TEST", 10, 1, 0, false); ctx.Ids.RegisterUnit(dead, BattleEntityOrigin.EnemySpawn);
            typeof(RuntimeUnit).GetMethod("MarkDead", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).Invoke(dead, null);
            ctx.Triggers.Register(TriggerEventKind.UnitDied, TriggerEffectClass.Other, src, (c, i) =>
                new EffectAction(BattleActionType.Trigger, "bus", cc =>
                {
                    seen.Add(cc.Queue.CurrentTriggerDepth);
                    cc.Queue.EnqueueMain(new EffectAction(BattleActionType.Trigger, "m", c3 => c3.Triggers.Dispatch(c3, new TriggerEventInfo(TriggerEventKind.UnitDied, dead))));
                }));
            ctx.Triggers.Dispatch(ctx, new TriggerEventInfo(TriggerEventKind.UnitDied, dead));
            ctx.Queue.Process();
            CollectionAssert.AreEqual(Enumerable.Range(1, 32), seen, "1, 2, 3 … 이중 증가(2, 4, 6 …) 없음");
            Assert.IsTrue(ctx.Queue.EmergencyStopped);
        }

        [Test]
        public void DepthPropagates_ThroughDeathAndNestedProcess()
        {
            var ctx = NewCtx(); var seen = new Dictionary<string, int>();
            ctx.Queue.EnqueueTrigger(new EffectAction(BattleActionType.Trigger, "t1", c =>
            {
                seen["t1"] = c.Queue.CurrentTriggerDepth;
                c.Queue.EnqueueDeath(new EffectAction(BattleActionType.Death, "d", cc =>
                {
                    seen["d"] = cc.Queue.CurrentTriggerDepth;
                    cc.Queue.EnqueueTrigger(new EffectAction(BattleActionType.Trigger, "t2", c3 =>
                    {
                        seen["t2"] = c3.Queue.CurrentTriggerDepth;
                        c3.Queue.EnqueueTrigger(new EffectAction(BattleActionType.Trigger, "t3", c4 => seen["t3"] = c4.Queue.CurrentTriggerDepth));
                        c3.Queue.Process(); // 중첩 Process에서도 같은 깊이 규칙
                    }));
                }));
            }));
            ctx.Queue.Process();
            Assert.AreEqual(1, seen["t1"]); Assert.AreEqual(1, seen["d"]); Assert.AreEqual(2, seen["t2"]); Assert.AreEqual(3, seen["t3"]);
            Assert.IsFalse(ctx.Queue.EmergencyStopped);
        }

        [Test]
        public void ExplicitDepth33_StopsAtRegistration_NotExecuted_IndependentOfOtherLimits()
        {
            var ctx = NewCtx(); int ran = 0;
            Assert.IsTrue(ctx.Queue.EnqueueTrigger(Act(BattleActionType.Trigger, "d32", null, _ => ran++).WithDepth(32)), "깊이 32는 등록된다");
            Assert.IsFalse(ctx.Queue.EmergencyStopped);
            Assert.IsFalse(ctx.Queue.EnqueueTrigger(Act(BattleActionType.Trigger, "d33", null, _ => ran++).WithDepth(33)));
            Assert.IsTrue(ctx.Queue.EmergencyStopped);
            Assert.AreEqual(0, ctx.Queue.PendingCount, "잔존 큐 정리");
            ctx.Queue.Process();
            Assert.AreEqual(0, ran);
            Assert.AreEqual(1, ctx.Queue.TotalEnqueued, "거부된 33은 누적에 세지 않는다");
        }

        // ---------- FIX-005-01: 실행 직전 비상 중단 재확인 ----------

        private static void AssertNoExecutionAfterEmergency(BattleContext ctx, JudgmentEventBatch batch, string name, bool ran, int totalExecutedBefore)
        {
            Assert.IsTrue(ctx.Queue.EmergencyStopped);
            Assert.IsFalse(ran, "비상 중단 이후 시작하지 않은 행동은 실행하지 않는다");
            Assert.AreEqual(totalExecutedBefore, ctx.Queue.TotalExecuted, "TotalExecuted는 증가하지 않는다");
            Assert.IsFalse(batch.Events.Any(e => e.Kind == BattleEventKind.ActionExecuted && e.DetailCode == name), "정상 ActionExecuted 사건 없음");
            Assert.AreEqual(1, batch.Events.Count(e => e.Kind == BattleEventKind.EmergencyStopped), "비상 중단 진단은 한 번만");
            Assert.IsFalse(batch.Events.Any(e => e.Kind == BattleEventKind.Diagnostic && e.DetailCode.StartsWith("Cancelled:", StringComparison.Ordinal)), "비상 중단 뒤 취소 진단도 남기지 않는다");
        }

        [Test]
        public void Fix005_01_QualificationTriggersNestedProcessBudgetOverflow_OuterActionIsNotExecuted()
        {
            var ctx = NewCtx(); bool ran = false;
            var batch = ctx.ExecuteJudgment(new JudgmentInputRecord("Q-nested"), c =>
            {
                var outer = new EffectAction(BattleActionType.Trigger, "outer", _ => ran = true);
                outer.ExecutionQualification = cc =>
                {
                    int n = 0; Action<BattleContext> step = null;
                    step = x => { n++; x.Queue.EnqueueMain(new EffectAction(BattleActionType.Trigger, "m", step)); };
                    cc.Queue.EnqueueMain(new EffectAction(BattleActionType.Trigger, "m", step));
                    cc.Queue.Process(); // 중첩 Process가 같은 예산을 소진한다
                    return true;
                };
                c.Queue.EnqueueMain(outer);
            });
            AssertNoExecutionAfterEmergency(ctx, batch, "outer", ran, ctx.Queue.TotalExecuted);
            Assert.AreEqual(999, ctx.Queue.TotalExecuted, "중첩에서 이미 실행된 999건은 유지, 바깥 행동은 미실행");
        }

        [Test]
        public void Fix005_01_QualificationRegistersDepth33_OuterActionIsNotExecuted()
        {
            var ctx = NewCtx(); bool ran = false;
            var batch = ctx.ExecuteJudgment(new JudgmentInputRecord("Q-depth"), c =>
            {
                var outer = new EffectAction(BattleActionType.Trigger, "outer", _ => ran = true);
                outer.ExecutionQualification = cc =>
                {
                    cc.Queue.EnqueueTrigger(new EffectAction(BattleActionType.Trigger, "deep", _ => { }).WithDepth(BattleLimits.MaxTriggerDepth + 1));
                    return true;
                };
                c.Queue.EnqueueMain(outer);
            });
            AssertNoExecutionAfterEmergency(ctx, batch, "outer", ran, 0);
        }

        [Test]
        public void Fix005_01_LogCallbackCausesEmergency_OuterActionIsNotExecuted_NormalLogAndQualificationUnchanged()
        {
            var ctx = NewCtx(); bool ran = false; var logs = new List<string>();
            ctx.Queue.Log += m =>
            {
                logs.Add(m);
                if (m.Contains("execute outer")) ctx.Queue.EnqueueTrigger(new EffectAction(BattleActionType.Trigger, "deep", _ => { }).WithDepth(BattleLimits.MaxTriggerDepth + 1));
            };
            var batch = ctx.ExecuteJudgment(new JudgmentInputRecord("Log-emergency"), c =>
                c.Queue.EnqueueMain(new EffectAction(BattleActionType.Trigger, "outer", _ => ran = true)));
            AssertNoExecutionAfterEmergency(ctx, batch, "outer", ran, 0);

            // 정상 경로: 로그 호출과 자격 검사는 그대로
            var ok = NewCtx(); var okLogs = new List<string>(); int qual = 0; bool okRan = false;
            ok.Queue.Log += m => okLogs.Add(m);
            var act = new EffectAction(BattleActionType.Trigger, "normal", _ => okRan = true) { ExecutionQualification = _ => { qual++; return true; } };
            ok.Queue.EnqueueMain(act); ok.Queue.Process();
            Assert.IsTrue(okRan); Assert.AreEqual(1, qual); Assert.AreEqual(1, ok.Queue.TotalExecuted);
            CollectionAssert.Contains(okLogs, "[Queue] execute normal");
        }

        // ---------- FIX-005-02: 큐 항목별 등록 깊이 보존 ----------

        [Test]
        public void Fix005_02_01_DepthChangedAfterRegistration_DoesNotChangeExecutionDepth()
        {
            var ctx = NewCtx(); var seen = new Dictionary<string, int>();
            EffectAction c = null, b = null;
            c = new EffectAction(BattleActionType.Trigger, "C", x => seen["C"] = x.Queue.CurrentTriggerDepth);
            b = new EffectAction(BattleActionType.Trigger, "B", x => { seen["B"] = x.Queue.CurrentTriggerDepth; x.Queue.EnqueueTrigger(c); });
            var a = new EffectAction(BattleActionType.Trigger, "A", x =>
            {
                seen["A"] = x.Queue.CurrentTriggerDepth;
                x.Queue.EnqueueTrigger(b); // 등록 깊이 2
                x.Queue.EnqueueDeath(new EffectAction(BattleActionType.Death, "mut", _ => b.TriggerDepth = 0)); // B 실행 전에 공개 값을 바꾼다
            });
            ctx.Queue.EnqueueTrigger(a);
            ctx.Queue.Process();
            Assert.AreEqual(1, seen["A"]);
            Assert.AreEqual(2, seen["B"], "등록 시 확정한 깊이로 실행된다");
            Assert.AreEqual(3, seen["C"], "후속 Trigger는 깊이 3");
        }

        [Test]
        public void Fix005_02_02_Depth32_ChangedToZero_StillStopsAtDepth33()
        {
            var ctx = NewCtx(); int t33Ran = 0, afterRan = 0; var seen = new List<int>();
            Action<BattleContext, int> stage = null;
            stage = (x, depth) =>
            {
                seen.Add(x.Queue.CurrentTriggerDepth);
                if (depth == 32)
                {
                    x.Queue.EnqueueMain(new EffectAction(BattleActionType.Trigger, "after", _ => afterRan++));
                    x.Queue.EnqueueTrigger(new EffectAction(BattleActionType.Trigger, "t33", _ => t33Ran++));
                    return;
                }
                if (depth == 31)
                {
                    var t32 = new EffectAction(BattleActionType.Trigger, "t32", y => stage(y, 32));
                    x.Queue.EnqueueTrigger(t32);
                    x.Queue.EnqueueDeath(new EffectAction(BattleActionType.Death, "mut", _ => t32.TriggerDepth = 0));
                    return;
                }
                x.Queue.EnqueueMain(new EffectAction(BattleActionType.Trigger, "hop", y => y.Queue.EnqueueTrigger(new EffectAction(BattleActionType.Trigger, "t", z => stage(z, depth + 1)))));
            };
            ctx.Queue.EnqueueTrigger(new EffectAction(BattleActionType.Trigger, "t1", z => stage(z, 1)));
            ctx.Queue.Process();
            CollectionAssert.AreEqual(Enumerable.Range(1, 32), seen, "깊이 32는 유지되어 실행된다");
            Assert.IsTrue(ctx.Queue.EmergencyStopped, "후속 Trigger는 깊이 33이므로 비상 중단");
            Assert.AreEqual(0, t33Ran, "33번째 Trigger는 실행되지 않는다");
            Assert.AreEqual(0, afterRan, "추가 행동 실행 차단");
            Assert.AreEqual(0, ctx.Queue.PendingCount);
        }

        [Test]
        public void Fix005_02_03_DerivedMainAndDeath_KeepRegisteredInheritedDepth()
        {
            var ctx = NewCtx(); var seen = new Dictionary<string, int>();
            var m = new EffectAction(BattleActionType.Trigger, "M", x =>
            {
                seen["M"] = x.Queue.CurrentTriggerDepth;
                x.Queue.EnqueueTrigger(new EffectAction(BattleActionType.Trigger, "fromM", y => seen["fromM"] = y.Queue.CurrentTriggerDepth));
            });
            var d = new EffectAction(BattleActionType.Death, "D", x =>
            {
                seen["D"] = x.Queue.CurrentTriggerDepth;
                x.Queue.EnqueueTrigger(new EffectAction(BattleActionType.Trigger, "fromD", y => seen["fromD"] = y.Queue.CurrentTriggerDepth));
            });
            ctx.Queue.EnqueueTrigger(new EffectAction(BattleActionType.Trigger, "T1", x =>
            {
                x.Queue.EnqueueMain(m); x.Queue.EnqueueDeath(d);
                m.TriggerDepth = 0; d.TriggerDepth = 0; // 등록 뒤 변경
            }));
            ctx.Queue.Process();
            Assert.AreEqual(1, seen["D"]); Assert.AreEqual(1, seen["M"]);
            Assert.AreEqual(2, seen["fromD"]); Assert.AreEqual(2, seen["fromM"]);
        }

        [Test]
        public void Fix005_02_04_SameActionObjectRegisteredAtDifferentDepths_KeepsEachEntryDepth()
        {
            var ctx = NewCtx(); var seen = new List<int>();
            var s = new EffectAction(BattleActionType.Trigger, "S", x => seen.Add(x.Queue.CurrentTriggerDepth));
            ctx.Queue.EnqueueTrigger(new EffectAction(BattleActionType.Trigger, "T1", x =>
            {
                x.Queue.EnqueueTrigger(new EffectAction(BattleActionType.Trigger, "T2", y => y.Queue.EnqueueTrigger(s))); // S 두 번째 등록: 깊이 3
                x.Queue.EnqueueTrigger(s); // S 첫 번째 등록: 깊이 2
            }));
            ctx.Queue.Process();
            CollectionAssert.AreEqual(new[] { 2, 3 }, seen, "각 등록의 깊이가 서로 덮어쓰이지 않는다");
        }

        [Test]
        public void Fix005_02_05_DepthRestored_AfterExceptionAndNestedProcess()
        {
            var ctx = NewCtx();
            ctx.Queue.EnqueueTrigger(new EffectAction(BattleActionType.Trigger, "boom", _ => throw new InvalidOperationException("x")));
            Assert.Throws<InvalidOperationException>(() => ctx.Queue.Process());
            Assert.AreEqual(0, ctx.Queue.CurrentTriggerDepth, "예외 뒤 깊이 복원");
            Assert.IsFalse(ctx.Queue.IsProcessing);

            int inner = -1, after = -1;
            ctx.Queue.EnqueueTrigger(new EffectAction(BattleActionType.Trigger, "outer", x =>
            {
                x.Queue.EnqueueTrigger(new EffectAction(BattleActionType.Trigger, "inner", y => inner = y.Queue.CurrentTriggerDepth));
                x.Queue.Process();
                after = x.Queue.CurrentTriggerDepth;
            }));
            ctx.Queue.Process();
            Assert.AreEqual(2, inner); Assert.AreEqual(1, after, "중첩 Process 뒤 바깥 행동의 깊이로 복원");
            Assert.AreEqual(0, ctx.Queue.CurrentTriggerDepth);
        }

        [Test]
        public void Fix005_02_CancelledLogCallbackCausesEmergency_NoCancelledDiagnosticAfterStop()
        {
            var ctx = NewCtx();
            ctx.Queue.Log += m =>
            {
                if (m.Contains("cancelled")) ctx.Queue.EnqueueTrigger(new EffectAction(BattleActionType.Trigger, "deep", _ => { }).WithDepth(BattleLimits.MaxTriggerDepth + 1));
            };
            var batch = ctx.ExecuteJudgment(new JudgmentInputRecord("Cancel-log"), c =>
            {
                var cancelled = new EffectAction(BattleActionType.Trigger, "cx", _ => { });
                cancelled.Cancel();
                c.Queue.EnqueueMain(cancelled);
            });
            Assert.IsTrue(ctx.Queue.EmergencyStopped);
            Assert.AreEqual(1, batch.Events.Count(e => e.Kind == BattleEventKind.EmergencyStopped));
            Assert.IsFalse(batch.Events.Any(e => e.Kind == BattleEventKind.Diagnostic && e.DetailCode.StartsWith("Cancelled:", StringComparison.Ordinal)), "비상 중단 이후 취소 진단을 추가하지 않는다");
        }

        // ---------- IMP-071 사건 기록 ----------

        [Test]
        public void Depth33_InsideJudgment_RecordsSingleEmergencyEventWithCause_AndResultEmergencyStopped()
        {
            var ctx = NewCtx();
            var batch = ctx.ExecuteJudgment(new JudgmentInputRecord("DepthOverflow"), c =>
            {
                c.Queue.EnqueueTrigger(new EffectAction(BattleActionType.Trigger, "t", _ => { }) { TriggerDepth = BattleLimits.MaxTriggerDepth + 1 });
                c.Queue.EnqueueTrigger(new EffectAction(BattleActionType.Trigger, "never", _ => Assert.Fail("깊이 33 이후 행동은 실행되면 안 된다")));
            });
            Assert.AreEqual(JudgmentResultCode.EmergencyStopped, batch.ResultCode);
            Assert.AreEqual(1, batch.Events.Count(e => e.Kind == BattleEventKind.EmergencyStopped), "비상 중단 사건은 한 번만");
            Assert.IsFalse(batch.Events.Any(e => e.DetailCode != null && e.DetailCode.StartsWith("MaxTriggerDepthExceeded:", StringComparison.Ordinal)));
            Assert.IsTrue(JudgmentRecorder.VerifyBatchIntegrity(batch).IsValid);
        }

        [Test]
        public void Attempt1001_InsideJudgment_RecordsSingleEmergencyEvent_AndSameInputIsDeterministic()
        {
            Func<JudgmentEventBatch> run = () =>
            {
                var ctx = NewCtx(); int n = 0; Action<BattleContext> step = null;
                step = c => { n++; c.Queue.EnqueueMain(new EffectAction(BattleActionType.Trigger, "m", step)); };
                return ctx.ExecuteJudgment(new JudgmentInputRecord("Budget"), c => c.Queue.EnqueueMain(new EffectAction(BattleActionType.Trigger, "m", step)));
            };
            var a = run(); var b = run();
            Assert.AreEqual(JudgmentResultCode.EmergencyStopped, a.ResultCode);
            Assert.AreEqual(1, a.Events.Count(e => e.Kind == BattleEventKind.EmergencyStopped));
            CollectionAssert.AreEqual(a.Events.Select(e => (e.Sequence, e.Kind, e.DetailCode)).ToList(), b.Events.Select(e => (e.Sequence, e.Kind, e.DetailCode)).ToList(), "같은 입력은 같은 사건 목록");
        }
    }

    internal static class ActionDepthExtensions
    {
        public static T WithDepth<T>(this T action, int depth) where T : BattleAction { action.TriggerDepth = depth; return action; }
    }
}
