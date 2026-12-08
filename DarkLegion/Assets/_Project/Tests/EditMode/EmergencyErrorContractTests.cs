using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using DarkLegion.Core;
using NUnit.Framework;

namespace DarkLegion.Tests.EditMode
{
    /// <summary>
    /// IMP-006 비상 중단 및 오류 계약 (`RD-01` §6.3·D-91, `RD-05` §15, T5-43/45/46/66).
    /// 승인 A~F: 호출부 최소 보호, BattleOutcome.EmergencyStopped, 상태 유지, 역사 테스트, 후속 분리, 턴 제한 보류.
    /// </summary>
    [Category("Stage1")]
    public class EmergencyErrorContractTests
    {
        private static BattleContext NewCtx(int seed = 21) => new BattleContext(seed) { DataVersion = "RD18-V1.0" };

        private static void ForceEmergencyByDepth(BattleContext ctx)
        {
            ctx.Queue.EnqueueTrigger(new EffectAction(BattleActionType.Trigger, "d33", null)
            {
                TriggerDepth = BattleLimits.MaxTriggerDepth + 1
            });
        }

        private sealed class MemoryFiles : ISaveFileSystem
        {
            readonly Dictionary<string, string> _files = new Dictionary<string, string>();
            public void CreateDirectory(string path) { }
            public bool Exists(string path) => _files.ContainsKey(path);
            public string ReadAllText(string path) => _files[path];
            public void WriteAllText(string path, string contents) => _files[path] = contents;
            public void Move(string source, string destination) { _files[destination] = _files[source]; _files.Remove(source); }
            public void Replace(string source, string destination) { _files[destination] = _files[source]; _files.Remove(source); }
            public void Delete(string path) => _files.Remove(path);
            public string[] GetFiles(string path, string pattern) => _files.Keys.Where(k => k.EndsWith(".tmp", StringComparison.Ordinal)).ToArray();
        }

        private static void ForceEmergencyByBudget(BattleContext ctx)
        {
            int executed = 0;
            Action<BattleContext> step = null;
            step = c =>
            {
                executed++;
                if (executed < 1001)
                    c.Queue.EnqueueMain(new EffectAction(BattleActionType.Trigger, "m", step));
            };
            ctx.Queue.EnqueueMain(new EffectAction(BattleActionType.Trigger, "m", step));
            ctx.Queue.Process();
        }

        private static RunState TinyRun(string id = "IMP006")
        {
            return RunFlow.NewRun(id, 3, "NEC", 80, new[] { "NEC_MON_001" }, Array.Empty<string>(), mode: RunMode.FiveFloors);
        }

        // ---------- B/C 결과 분리·상태 유지 ----------

        [Test]
        public void BattleOutcome_IncludesEmergencyStopped_DistinctFromDefeatAndVictory()
        {
            Assert.AreNotEqual(BattleOutcome.Defeat, BattleOutcome.EmergencyStopped);
            Assert.AreNotEqual(BattleOutcome.Victory, BattleOutcome.EmergencyStopped);
            Assert.AreEqual(BattleOutcome.None, (BattleOutcome)0);
            Assert.AreEqual(BattleOutcome.Victory, (BattleOutcome)1);
            Assert.AreEqual(BattleOutcome.Defeat, (BattleOutcome)2);
            Assert.AreEqual(BattleOutcome.EmergencyStopped, (BattleOutcome)3);
        }

        [Test]
        public void EvaluateOutcome_EmergencyStopped_IsNotDefeat_EvenWithLivingEnemies()
        {
            var ctx = NewCtx();
            ForceEmergencyByDepth(ctx);
            Assert.IsTrue(ctx.Queue.EmergencyStopped);
            Assert.AreEqual(BattleOutcome.EmergencyStopped, ctx.EvaluateOutcome(playerHp: 50, livingEnemies: 1));
            Assert.AreEqual(BattleOutcome.EmergencyStopped, ctx.Outcome);
            Assert.AreEqual(BattleOutcome.EmergencyStopped, ctx.EvaluateOutcome(50, 1), "반복 조회 안정");
        }

        [Test]
        public void EvaluateOutcome_NormalVictoryAndDefeat_Unchanged()
        {
            Assert.AreEqual(BattleOutcome.Victory, NewCtx().EvaluateOutcome(10, 0));
            Assert.AreEqual(BattleOutcome.Defeat, NewCtx().EvaluateOutcome(0, 2));
            Assert.AreEqual(BattleOutcome.Defeat, NewCtx().EvaluateOutcome(0, 0), "동시 0이면 패배 우선(기존)");
        }

        [Test]
        public void T5_46_EmergencyAfterVictoryCondition_IsEmergencyStopped_NotVictory()
        {
            // 원문: 비상 중단(승리 조건 충족 뒤 포함) → EmergencyStopped, 저장·보상·정산·메타 0
            var ctx = NewCtx();
            ctx.EvaluateOutcome(80, 0);
            Assert.AreEqual(BattleOutcome.Victory, ctx.Outcome);
            ForceEmergencyByDepth(ctx);
            Assert.AreEqual(BattleOutcome.EmergencyStopped, ctx.EvaluateOutcome(80, 0));
        }

        [Test]
        public void EmergencyStopped_Flag_IsNotCleared_ByProcessOrEvaluate()
        {
            var ctx = NewCtx();
            ForceEmergencyByDepth(ctx);
            Assert.IsTrue(ctx.Queue.EmergencyStopped);
            ctx.Queue.Process();
            ctx.EvaluateOutcome(50, 1);
            Assert.IsTrue(ctx.Queue.EmergencyStopped);
            ctx.Queue.EnqueueMain(new EffectAction(BattleActionType.Trigger, "x", null));
            Assert.AreEqual(0, ctx.Queue.PendingCount, "비상 중단 후 Main 등록이 무시된다");
        }

        // ---------- A Finish / 정산·메타 차단 ----------

        [Test]
        public void RunBattleFinish_Emergency_DoesNotApplyDefeatOrVictorySettlement_OrMeta()
        {
            var data = StageOneBattleSim.Loaded();
            var run = TinyRun();
            var metaBefore = run.MetaProgress.Copy();
            int deckCount = run.Deck.Count;
            var hp = run.CurrentHp;

            var ctx = RunBattle.Start(run, data);
            ForceEmergencyByDepth(ctx);
            Assert.AreEqual(BattleOutcome.EmergencyStopped, ctx.EvaluateOutcome());

            RunBattle.Finish(run, ctx);
            Assert.AreEqual(RunOutcome.InProgress, run.Outcome, "런 패배로 확정하지 않는다");
            Assert.AreEqual(hp, run.CurrentHp, "HP 반영(정상 정산) 없음");
            Assert.AreEqual(metaBefore.TotalSacrifice, run.MetaProgress.TotalSacrifice, "메타 희생 누적 없음");
            Assert.AreEqual(deckCount, run.Deck.Count);

            RunBattle.Finish(run, ctx);
            Assert.AreEqual(RunOutcome.InProgress, run.Outcome, "반복 Finish 부작용 없음");
            Assert.AreEqual(metaBefore.TotalSacrifice, run.MetaProgress.TotalSacrifice);
        }

        [Test]
        public void RunBattleFinish_NormalDefeatAndVictory_StillSettle()
        {
            var data = StageOneBattleSim.Loaded();
            var defeatRun = TinyRun("DEF");
            var defeat = RunBattle.Start(defeatRun, data);
            defeat.Player.CurrentHP = 0;
            Assert.AreEqual(BattleOutcome.Defeat, defeat.EvaluateOutcome());
            RunBattle.Finish(defeatRun, defeat);
            Assert.AreEqual(RunOutcome.Defeat, defeatRun.Outcome);
            Assert.AreEqual(0, defeatRun.CurrentHp);

            var winRun = TinyRun("WIN");
            for (int i = 0; i < 8; i++) RunFlow.CompleteNode(winRun);
            var win = RunBattle.Start(winRun, data);
            Assert.AreEqual(BattleOutcome.Victory, win.EvaluateOutcome(win.Player.CurrentHP, 0));
            int hp = win.Player.CurrentHP;
            RunBattle.Finish(winRun, win);
            Assert.AreEqual(RunOutcome.InProgress, winRun.Outcome);
            Assert.AreEqual(hp, winRun.CurrentHp);
        }

        // ---------- A 체크포인트 보호 ----------

        [Test]
        public void Checkpoint_Preserved_WhenEmergency_DoesNotOverwriteWithSettlement()
        {
            var data = StageOneBattleSim.Loaded();
            var run = TinyRun("CKPT");
            var entry = RunSave.Capture(run, RunSavePhase.BattleEntry);
            var entryJson = SaveJson.Write(entry);
            var store = new SaveFileStore("imp006-ckpt", new MemoryFiles());
            Assert.IsTrue(store.SaveRun(entry));

            var ctx = RunBattle.Start(run, data);
            ForceEmergencyByDepth(ctx);
            Assert.AreEqual(BattleOutcome.EmergencyStopped, ctx.EvaluateOutcome());
            RunBattle.Finish(run, ctx);

            // 상위 저장 경로와 동일하게: 비상 중단이면 정산 캡처를 쓰지 않는다.
            Assert.IsFalse(BattleOutcomeClassification.AllowsNormalSettlement(ctx.Outcome));
            var loaded = store.LoadRun();
            Assert.AreEqual(RunSavePhase.BattleEntry, loaded.Phase);
            Assert.AreEqual(entryJson, SaveJson.Write(loaded), "기존 BattleEntry 체크포인트 보존");
        }

        // ---------- A UI/세션 최소 보호 ----------

        [Test]
        public void BattleScreenSession_Emergency_BlocksProgressInputs_AndSettleDoesNotChangeRun()
        {
            var data = StageOneBattleSim.Loaded();
            var run = TinyRun("UI");
            var session = BattleScreenSession.Start(run, data);
            ForceEmergencyByDepth(session.Context);
            // EvaluateOutcome를 직접 부르지 않아도 Allows/Capture가 동기화한다.
            Assert.IsFalse(session.Allows(BattleScreenInput.EndTurn));
            Assert.IsFalse(session.Allows(BattleScreenInput.Summon));
            Assert.IsTrue(session.Allows(BattleScreenInput.Inspect));
            Assert.AreEqual(BattleOutcome.EmergencyStopped, session.Context.Outcome);

            var snap = session.Capture();
            Assert.AreEqual(BattleOutcome.EmergencyStopped, snap.Outcome);

            var metaBefore = run.MetaProgress.TotalSacrifice;
            session.Settle();
            session.Settle();
            Assert.AreEqual(RunOutcome.InProgress, run.Outcome);
            Assert.AreEqual(metaBefore, run.MetaProgress.TotalSacrifice);
        }

        [Test]
        public void RunMapSession_Emergency_Result_HasNoReward_AndConfirmRewardFails()
        {
            var data = StageOneBattleSim.Loaded();
            var map = new RunMapSession(TinyRun("MAP"), data);
            var battle = map.EnterBattle();
            ForceEmergencyByDepth(battle.Context);
            Assert.AreEqual(BattleOutcome.EmergencyStopped, battle.Context.EvaluateOutcome());

            var result = map.Result();
            Assert.AreEqual(BattleOutcome.EmergencyStopped, result.Battle);
            Assert.AreEqual(0, result.RewardGold);
            Assert.IsFalse(result.CanConfirm);
            Assert.IsFalse(map.ConfirmReward(null, null));
            Assert.AreEqual(RunOutcome.InProgress, map.Run.Outcome);
        }

        // ---------- E simulation_error ----------

        [Test]
        public void SimulationClassification_EmergencyIsSimulationError_NotDefeat()
        {
            Assert.AreEqual("simulation_error", BattleOutcomeClassification.ForSimulation(BattleOutcome.EmergencyStopped));
            Assert.AreEqual("Defeat", BattleOutcomeClassification.ForSimulation(BattleOutcome.Defeat));
            Assert.AreEqual("Victory", BattleOutcomeClassification.ForSimulation(BattleOutcome.Victory));
            Assert.AreEqual(BattleOutcomeClassification.SimulationError, "simulation_error");
        }

        // ---------- D 역사 테스트 ----------

        [Test]
        public void T5_43_LongBattleProgresses_ButInfiniteJuChainEmergencyStops()
        {
            // 원문: 장기전(반복 상태) vs JU 내 무한 연쇄 — 전자는 진행, 후자는 비상 중단
            var longBattle = NewCtx();
            var log = new List<string>();
            for (int turn = 0; turn < 30; turn++)
            {
                for (int i = 0; i < 30; i++)
                    longBattle.Queue.EnqueueMain(new EffectAction(BattleActionType.Trigger, "a", c => log.Add("a")));
                longBattle.Queue.Process();
            }
            Assert.IsFalse(longBattle.Queue.EmergencyStopped);
            Assert.AreEqual(900, log.Count);
            Assert.AreEqual(BattleOutcome.None, longBattle.EvaluateOutcome(50, 1));

            var infinite = NewCtx();
            Action<BattleContext> loop = null;
            loop = c => c.Queue.EnqueueTrigger(new EffectAction(BattleActionType.Trigger, "L", loop));
            infinite.Queue.EnqueueMain(new EffectAction(BattleActionType.Trigger, "M", c => c.Queue.EnqueueTrigger(new EffectAction(BattleActionType.Trigger, "L", loop))));
            infinite.Queue.Process();
            Assert.IsTrue(infinite.Queue.EmergencyStopped);
            Assert.AreEqual(BattleOutcome.EmergencyStopped, infinite.EvaluateOutcome(50, 1));
            Assert.AreEqual(0, infinite.Queue.PendingCount);
        }

        [Test]
        public void T5_45_Depth33_IsEmergencyStopped_WithoutNormalSettlement()
        {
            // 원문: 트리거 깊이 33 → EmergencyStopped (버림·정상 정착 없음)
            var ctx = NewCtx();
            ctx.Events.BeginJudgment(new JudgmentInputRecord("T5-45"), ctx.DataVersion);
            Assert.IsFalse(ctx.Queue.EnqueueTrigger(new EffectAction(BattleActionType.Trigger, "d33", null) { TriggerDepth = 33 }));
            Assert.IsTrue(ctx.Queue.EmergencyStopped);
            var batch = ctx.Events.SettleJudgment(JudgmentResultCode.EmergencyStopped);
            Assert.AreEqual(JudgmentResultCode.EmergencyStopped, batch.ResultCode);
            Assert.AreEqual(1, batch.Events.Count(e => e.Kind == BattleEventKind.EmergencyStopped));
            Assert.AreEqual(BattleOutcome.EmergencyStopped, ctx.EvaluateOutcome(50, 1));
            Assert.AreEqual(0, ctx.Queue.PendingCount);
        }

        [Test]
        public void T5_66_Depth33_AfterVictoryCondition_BlocksSaveRewardSettlementMeta()
        {
            // 원문: 깊이 33(승리 조건 충족 뒤 포함) → EmergencyStopped, 저장·보상·정산·메타 0, 체크포인트 보존
            var data = StageOneBattleSim.Loaded();
            var run = TinyRun("T566");
            var entry = RunSave.Capture(run, RunSavePhase.BattleEntry);
            var store = new SaveFileStore("imp006-t566", new MemoryFiles());
            Assert.IsTrue(store.SaveRun(entry));
            string before = SaveJson.Write(store.LoadRun());
            var metaBefore = run.MetaProgress.Copy();

            var ctx = RunBattle.Start(run, data);
            ctx.EvaluateOutcome(ctx.Player.CurrentHP, 0);
            Assert.AreEqual(BattleOutcome.Victory, ctx.Outcome);
            ForceEmergencyByDepth(ctx);
            Assert.AreEqual(BattleOutcome.EmergencyStopped, ctx.EvaluateOutcome());
            RunBattle.Finish(run, ctx);

            Assert.AreEqual(RunOutcome.InProgress, run.Outcome);
            Assert.AreEqual(metaBefore.TotalSacrifice, run.MetaProgress.TotalSacrifice);
            Assert.AreEqual(metaBefore.CardsPlayed, run.MetaProgress.CardsPlayed);
            Assert.AreEqual("simulation_error", BattleOutcomeClassification.ForSimulation(ctx.Outcome));
            Assert.AreEqual(before, SaveJson.Write(store.LoadRun()));
            Assert.IsFalse(BattleOutcomeClassification.AllowsNormalSettlement(ctx.Outcome));
        }

        [Test]
        public void JudgmentResultCode_MatchesBattleOutcome_OnEmergency()
        {
            var ctx = NewCtx();
            var batch = ctx.ExecuteJudgment(new JudgmentInputRecord("IMP006-JU"), c => ForceEmergencyByBudget(c));
            Assert.IsTrue(ctx.Queue.EmergencyStopped);
            Assert.AreEqual(JudgmentResultCode.EmergencyStopped, batch.ResultCode);
            Assert.AreEqual(BattleOutcome.EmergencyStopped, ctx.Outcome);

            // IMP-009 FIX-009-02: 이미 비상 중단된 전투에서 추가 JU 생성 금지(순번 불변)
            int nextJu = ctx.Events.NextJuSequence;
            int nextEv = ctx.Events.NextEventSequence;
            Assert.Throws<InvalidOperationException>(() =>
                ctx.ExecuteJudgment(new JudgmentInputRecord("IMP006-JU-AFTER"), _ => Assert.Fail()));
            Assert.AreEqual(nextJu, ctx.Events.NextJuSequence);
            Assert.AreEqual(nextEv, ctx.Events.NextEventSequence);
        }

        [Test]
        public void F_MaxTurnCount_IsMeasurementGuard_NotProductDefeat()
        {
            // IMP-011: MaxTurnCount는 시뮬 측정 가드(MeasurementTurnGuard)이며 제품 패배 조건이 아니다 (SAFE-011-06·10).
            // 변경 전: Turn>=MaxTurnCount 종료 시 Defeat. 변경 후: 라운드 수만으로 Defeat/EmergencyStopped 없음.
            var ctx = NewCtx();
            Assert.AreEqual(BattleLimits.MeasurementTurnGuard, BattleLimits.MaxTurnCount);
            for (int i = 0; i < 35; i++) ctx.BeginTurn();
            ctx.State = BattleState.TurnEnd;
            Assert.AreEqual(35, ctx.Turn);
            Assert.AreEqual(BattleOutcome.None, ctx.EvaluateOutcome(50, 1));
            Assert.AreNotEqual(BattleOutcome.EmergencyStopped, ctx.Outcome);
        }

        // ---------- FIX-006-01~04 ----------

        [Test]
        public void FIX_006_01_Emergency_DoesNotAutoResume_OrOfferResultNavigation()
        {
            // Resume(BattleEntry)는 EnterBattle로 새 전투를 연다 → 비상 중단에서 금지.
            Assert.IsFalse(BattleOutcomePersistence.ShouldAutoResumeAfterBattle(BattleOutcome.EmergencyStopped));
            Assert.IsTrue(BattleOutcomePersistence.ShouldAutoResumeAfterBattle(BattleOutcome.Defeat));
            Assert.IsFalse(BattleOutcomePersistence.ShouldOfferBattleResultNavigation(BattleOutcome.EmergencyStopped));
            Assert.IsTrue(BattleOutcomePersistence.ShouldOfferBattleResultNavigation(BattleOutcome.Victory));
            Assert.IsTrue(BattleOutcomePersistence.ShouldOfferBattleResultNavigation(BattleOutcome.Defeat));
        }

        [Test]
        public void FIX_006_02_Commit_SkipsAfterCallback_WhenEmergencyConfirmed()
        {
            var data = StageOneBattleSim.Loaded();
            var session = BattleScreenSession.Start(TinyRun("AFTER"), data);
            bool afterCalled = false;
            var commit = typeof(BattleScreenSession).GetMethod("Commit", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.IsNotNull(commit);
            var ok = (bool)commit.Invoke(session, new object[]
            {
                (Func<bool>)(() =>
                {
                    ForceEmergencyByDepth(session.Context);
                    return true;
                }),
                (Action)(() => afterCalled = true)
            });
            Assert.IsTrue(ok, "act 자체 성공 계약은 유지");
            Assert.IsFalse(afterCalled, "비상 중단 후 정상 after(튜토리얼 등) 차단");
            Assert.AreEqual(BattleOutcome.EmergencyStopped, session.Context.Outcome);
            session.Settle();
            Assert.AreEqual(BattleOutcome.EmergencyStopped, session.Capture().Outcome);
        }

        [Test]
        public void FIX_006_02_Emergency_SkipsTutorialReconcile_AndCheckpointOverwriteGuards()
        {
            Assert.IsFalse(BattleOutcomePersistence.ShouldOverwriteBattleEntryCheckpoint(BattleOutcome.EmergencyStopped));
            Assert.IsFalse(BattleOutcomePersistence.ShouldReconcileTutorialAfterBattle(BattleOutcome.EmergencyStopped));
            Assert.IsTrue(BattleOutcomePersistence.ShouldOverwriteBattleEntryCheckpoint(BattleOutcome.Victory));
            Assert.IsTrue(BattleOutcomePersistence.ShouldReconcileTutorialAfterBattle(BattleOutcome.Defeat));
        }

        [Test]
        public void FIX_006_03_StageOneBattleSim_EmergencyIsSimulationError_NotDefeatStat()
        {
            var enc = StageOneBattleSim.Encounters(1).First();
            var ctx = StageOneBattleSim.Build(enc, false, 11);
            ForceEmergencyByDepth(ctx);
            Assert.AreEqual(BattleOutcome.EmergencyStopped, ctx.EvaluateOutcome());
            var result = new StageOneBattleSim.Result
            {
                Encounter = enc, Wave2 = false, Seed = 11,
                Outcome = ctx.Outcome, Turns = ctx.Turn,
                HpLoss = StageOneBattleSim.StartHp - Math.Max(0, ctx.Player.CurrentHP)
            };
            Assert.AreEqual(BattleOutcomeClassification.SimulationError, result.Classification);
            Assert.AreNotEqual("Defeat", result.Classification);
            Assert.IsFalse(BattleOutcomeClassification.AllowsNormalSettlement(result.Outcome));
        }

        [Test]
        public void FIX_006_04_PhysicalCheckpointFile_Preserved_ThroughProductPersistenceGuards()
        {
            string dir = Path.Combine(Path.GetTempPath(), "dl-imp006-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                var data = StageOneBattleSim.Loaded();
                var run = TinyRun("PHYS");
                var entry = RunSave.Capture(run, RunSavePhase.BattleEntry);
                // TutorialCompleted=true인 저장을 LoadRun하면 기존 계약상 메타 정합이 돈다.
                // 제품 비상 중단 경로는 Reconcile를 호출하지 않으므로, 여기서는 가드+파일 불변만 검증한다.
                entry.TutorialCompleted = true;
                var store = new SaveFileStore(dir, new PhysicalSaveFileSystem());
                Assert.IsTrue(store.SaveRun(entry));
                Assert.IsTrue(store.SaveMeta(MetaSaveDTO.New()));

                string runPath = Path.Combine(dir, SaveFileStore.RunFileName);
                string metaPath = Path.Combine(dir, SaveFileStore.MetaFileName);
                string runBefore = File.ReadAllText(runPath);
                string metaBefore = File.ReadAllText(metaPath);

                var ctx = RunBattle.Start(run, data);
                ForceEmergencyByDepth(ctx);
                Assert.AreEqual(BattleOutcome.EmergencyStopped, ctx.EvaluateOutcome());
                RunBattle.Finish(run, ctx);
                RunBattle.Finish(run, ctx); // 반복 종료

                // 제품 SaveBattleOutcome와 동일한 가드 경로 — 비상 중단이면 저장/정합 호출 자체를 하지 않는다.
                Assert.IsFalse(BattleOutcomePersistence.ShouldOverwriteBattleEntryCheckpoint(ctx.Outcome));
                Assert.IsFalse(BattleOutcomePersistence.ShouldReconcileTutorialAfterBattle(ctx.Outcome));
                if (BattleOutcomePersistence.ShouldOverwriteBattleEntryCheckpoint(ctx.Outcome))
                {
                    Assert.IsTrue(store.SaveRun(RunSave.CaptureSettlement(run, new SettlementPendingDTO
                    {
                        RunId = run.RunId, Outcome = RunOutcome.Defeat,
                        ReachedFloor = run.Floor, ReachedStageIndex = run.StageIndex
                    })));
                }
                if (BattleOutcomePersistence.ShouldReconcileTutorialAfterBattle(ctx.Outcome))
                    Assert.IsTrue(store.ReconcileTutorialCompletion(entry));

                Assert.AreEqual(runBefore, File.ReadAllText(runPath), "실제 파일 덮어쓰기 없음");
                Assert.AreEqual(metaBefore, File.ReadAllText(metaPath), "메타 파일 변경 없음");
                Assert.IsTrue(File.Exists(runPath));
                Assert.AreEqual(RunSavePhase.BattleEntry, SaveJson.Read(File.ReadAllText(runPath)).Phase);
                Assert.AreEqual(RunOutcome.InProgress, run.Outcome);
                Assert.IsFalse(MetaSaveJson.Read(File.ReadAllText(metaPath)).TutorialDone);
            }
            finally
            {
                try { Directory.Delete(dir, true); } catch { /* temp cleanup best-effort */ }
            }
        }
    }
}
