using System.Collections.Generic;
using System.IO;
using System.Linq;
using DarkLegion.Core;
using DarkLegion.Sim;
using DarkLegion.Tests.EditMode;
using NUnit.Framework;

namespace DarkLegion.Sim.Tests
{
    /// <summary>
    /// 시뮬레이터 정책. nec-bot 결과는 시드 2026 첫 전투의 기존 숫자이고, common-v1은 완주를 강제하지 않는다.
    /// </summary>
    public class SimPolicyTests
    {
        [TestCase(1000, 375, 615, 10, "Go", 0)]
        [TestCase(1000, 375, 614, 11, "Invalid", 0)]
        [TestCase(1000, 0, 0, 0, "Invalid", 0)]
        [TestCase(1000, 200, 800, 0, "NoGo Low", 0)]
        [TestCase(1000, 600, 400, 0, "NoGo High", 0)]
        [TestCase(1000, 300, 700, 0, "Inconclusive", 1000)]
        [TestCase(4000, 1200, 2800, 0, "Inconclusive", 0)]
        public void OfficialAssessment_UsesValidResultsAndWilsonBoundaries(int attempts, int wins, int losses, int errors, string expected, int additional)
        {
            var result = SimBatch.Assess(attempts, wins, losses, errors);
            Assert.AreEqual(expected, result.Decision);
            Assert.AreEqual(additional, result.Additional);
            if (wins + losses == 0) Assert.IsNull(result.Rate);
            else Assert.AreEqual((double)wins / (wins + losses), result.Rate);
        }

        [TestCase("M0", 0, 0)]
        [TestCase("M1-ELE", 1, 0)]
        [TestCase("M1-RARE", 0, 1)]
        [TestCase("M1-BEA", 2, 1)]
        [TestCase("M1-HOL", 3, 1)]
        [TestCase("M2", 4, 2)]
        public void Snapshot_UsesIndependentRegisteredUnlocks(string name, int classes, int pools)
        {
            var meta = RunSimulator.CreateSnapshot(name);
            Assert.AreEqual(classes, meta.UnlockedClasses.Count);
            Assert.AreEqual(pools, meta.UnlockedCards.Count);
            Assert.IsEmpty(meta.UnlockedRelics);
            if (name == "M2") CollectionAssert.AreEquivalent(new[] { "ELE", "BEA", "HOL", "NEU" }, meta.UnlockedClasses);
            meta.UnlockedClasses.Clear();
            Assert.AreEqual(classes, RunSimulator.CreateSnapshot(name).UnlockedClasses.Count);
        }

        [Test]
        public void ActualPlayerDamageAndHealing_ExcludeShieldAndExcess()
        {
            var map = RunMapSession.NewNecRun(StageOneBattleSim.Loaded(), 42, false);
            var battle = map.EnterBattle().Context;
            battle.Player.Shield = 40;
            new DamageAction { Target = battle.Player, BaseDamage = 10 }.Execute(battle);
            Assert.AreEqual(0, battle.MetaPlayerActualDamage);
            battle.Player.Shield = 0;
            battle.Player.CurrentHP = 74;
            battle.Heal(battle.Player, 20);
            Assert.AreEqual(6, battle.MetaPlayerHeal);
            battle.Player.CurrentHP = 3;
            new DamageAction { Target = battle.Player, BaseDamage = 20 }.Execute(battle);
            Assert.AreEqual(3, battle.MetaPlayerActualDamage);
        }

        [TestCase(80, 60, 20)]
        [TestCase(80, 72, 8)]
        [TestCase(50, 60, 0)]
        public void OfficialHpLoss_UsesEntryAndExitHp(int entry, int exit, int loss)
        {
            var battle = new BattleRecord { HpStart = entry, HpEnd = exit, CombatOutcome = "Victory" };
            Assert.AreEqual(loss, battle.NetHpLoss);
        }

        [Test]
        public void HpLossReport_IncludesCompletedCombatFromErrorRunAndExcludesInterruptedCombat()
        {
            var batch = new SimBatch { Scope = "floor", MaxFloor = 5 };
            var report = new SimReport { ClassId = "NEC", Status = "Error" };
            report.Battles.Add(new BattleRecord { Kind = "Battle", CombatOutcome = "Victory", HpStart = 80, HpEnd = 72, ActualHpDamage = 20, ActualHpHeal = 12 });
            report.Battles.Add(new BattleRecord { Kind = "Elite", CombatOutcome = "Defeat", HpStart = 20, HpEnd = 0 });
            report.Battles.Add(new BattleRecord { Kind = "Boss", CombatOutcome = "EmergencyStopped", HpStart = 80, HpEnd = 1 });
            batch.Runs.Add(report);
            string path = TempOutput();
            try
            {
                batch.Write(path);
                using var json = System.Text.Json.JsonDocument.Parse(File.ReadAllText(path));
                var hp = json.RootElement.GetProperty("classes")[0].GetProperty("hpLossByKind");
                Assert.AreEqual(8, hp.GetProperty("Battle").GetProperty("winMean").GetDouble());
                Assert.AreEqual(20, hp.GetProperty("Battle").GetProperty("damageTotal").GetInt32());
                Assert.AreEqual(12, hp.GetProperty("Battle").GetProperty("healTotal").GetInt32());
                Assert.AreEqual(20, hp.GetProperty("Elite").GetProperty("lossMean").GetDouble());
                Assert.AreEqual(0, hp.GetProperty("Boss").GetProperty("samples").GetInt32());
                Assert.AreEqual(System.Text.Json.JsonValueKind.Null, hp.GetProperty("Boss").GetProperty("netHpLossMean").ValueKind);
            }
            finally { Cleanup(path); }
        }

        sealed class RewardFiles : ISaveFileSystem
        {
            readonly Dictionary<string, string> files = new Dictionary<string, string>();
            public int Replaces;
            public int Writes;
            public bool FailReplace;
            public void CreateDirectory(string path) { }
            public bool Exists(string path) => files.ContainsKey(path);
            public string ReadAllText(string path) => files[path];
            public void WriteAllText(string path, string contents) { Writes++; files[path] = contents; }
            public void Move(string source, string destination) { files[destination] = files[source]; files.Remove(source); }
            public void Replace(string source, string destination)
            {
                Replaces++;
                if (FailReplace) throw new IOException("injected");
                Move(source, destination);
            }
            public void Delete(string path) => files.Remove(path);
            public string[] GetFiles(string path, string pattern) => System.Array.Empty<string>();
        }

        [TestCase(NodeKind.Battle, false, false, false, true)]
        [TestCase(NodeKind.Battle, true, false, false, true)]
        [TestCase(NodeKind.Battle, false, true, false, true)]
        [TestCase(NodeKind.Elite, false, false, false, false)]
        [TestCase(NodeKind.Elite, false, false, true, true)]
        [TestCase(NodeKind.Boss, false, false, false, true)]
        public void SimulatorReward_ConfirmsLegalChoices(NodeKind kind, bool skip, bool empty, bool pickRelic, bool succeeds)
        {
            var data = StageOneBattleSim.Loaded();
            var files = new RewardFiles();
            var store = new SaveFileStore("reward-test", files, data);
            var run = ClassSelectionFlow.StartNewRun("reward-test", 42, "NEC", MetaSaveDTO.New());
            run.Floor = kind == NodeKind.Boss ? 5 : 1;
            run.StageIndex = kind == NodeKind.Boss ? 8 : kind == NodeKind.Elite ? 4 : 0;
            var reward = RewardFlow.ForBattle(run, kind, data);
            if (empty) reward.CardChoices.Clear();
            Assert.IsTrue(store.SaveRun(RunSave.CaptureRewardPending(run, reward)));
            Assert.AreEqual(succeeds, RunSimulator.ConfirmReward(store, run.Floor, run.Node,
                skip || empty ? (int?)null : 0, pickRelic ? 0 : (int?)null, out var restored));
            if (!succeeds) { Assert.IsNull(restored); Assert.AreEqual(0, files.Replaces); return; }
            Assert.AreEqual(run.Deck.Count + (skip || empty ? 0 : 1), restored.Deck.Count);
            Assert.AreEqual(kind == NodeKind.Boss ? RunOutcome.Victory : RunOutcome.InProgress, restored.Outcome);
            Assert.AreEqual(1, files.Replaces);
        }

        [Test]
        public void SimulatorFinalReward_ReplaceFailurePreservesPendingAndAttemptsOneWrite()
        {
            var data = StageOneBattleSim.Loaded();
            var files = new RewardFiles();
            var store = new SaveFileStore("reward-test", files, data);
            var run = ClassSelectionFlow.StartNewRun("reward-test", 42, "NEC", MetaSaveDTO.New());
            run.Floor = 5;
            run.StageIndex = 8;
            Assert.IsTrue(store.SaveRun(RunSave.CaptureRewardPending(run, RewardFlow.ForBattle(run, NodeKind.Boss, data))));
            string before = files.ReadAllText(Path.Combine("reward-test", SaveFileStore.RunFileName));
            int writesBefore = files.Writes;
            files.FailReplace = true;
            Assert.IsFalse(RunSimulator.ConfirmReward(store, 5, 9, null, null, out var restored));
            Assert.IsNull(restored);
            Assert.AreEqual(1, files.Replaces);
            Assert.AreEqual(writesBefore + 1, files.Writes);
            Assert.AreEqual(before, files.ReadAllText(Path.Combine("reward-test", SaveFileStore.RunFileName)));
        }

        [Test]
        public void SimulatorPlay_FinalRewardFailureReportsErrorAndPreservesPending()
        {
            var data = StageOneBattleSim.Loaded();
            var files = new RewardFiles();
            var store = new SaveFileStore("reward-test", files, data);
            var run = ClassSelectionFlow.StartNewRun("reward-test", 42, "NEC", MetaSaveDTO.New());
            run.Floor = 5;
            run.StageIndex = 8;
            var map = new RunMapSession(run, data);
            var session = map.EnterBattle();
            Assert.AreEqual(BattleOutcome.Victory, session.Context.EvaluateOutcome(80, 0));
            string expected = SaveJson.Write(map.CaptureBattleReward());
            files.FailReplace = true;
            var report = new SimReport { ClassId = "NEC", Scope = "floor", MaxFloor = 5 };
            var method = typeof(RunSimulator).GetMethod("Play", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
            object[] args = { new SimOptions(), data, store, PolicyFactory.Create("nec-bot", "NEC", 42),
                run, map, session, NodeKind.Boss, report, null, null };
            method.Invoke(null, args);
            report.Status = (string)args[9];
            report.Reason = (string)args[10];
            Assert.AreEqual("Error", report.Status);
            Assert.AreEqual("SaveFailed", report.Reason);
            Assert.AreEqual("SaveFailed", report.Battles.Single().StopReason);
            Assert.AreEqual(expected, files.ReadAllText(Path.Combine("reward-test", SaveFileStore.RunFileName)));
            Assert.AreEqual(1, files.Replaces);
            Assert.AreEqual(2, files.Writes);
            var batch = new SimBatch { Scope = "floor", MaxFloor = 5 };
            batch.Runs.Add(report);
            string output = TempOutput();
            try
            {
                batch.Write(output);
                StringAssert.Contains("\"validResults\": 0", File.ReadAllText(output));
                StringAssert.Contains("\"errorRate\": 1", File.ReadAllText(output));
            }
            finally { Cleanup(output); }
        }

        sealed class EmergencyPolicy : IBattlePolicy
        {
            public string Name => "test";
            public int RejectedPlays => 0;
            public bool HitActionLimit => false;
            public string BlockReason => null;
            public IReadOnlyList<string> Notes => System.Array.Empty<string>();
            public PolicyTally Tally { get; } = new PolicyTally();
            public void BeginBattle() { }
            public void PlayMainPhase(BattleContext ctx, int maxActions)
            {
                for (int i = 0; i <= BattleLimits.MaxQueueCount; i++)
                    ctx.Queue.EnqueueMain(new EffectAction(BattleActionType.Trigger, "test", c => { }));
            }
            public int ChooseRewardCard(CardCatalog cards, string classId, IReadOnlyList<string> deck, string[] choices) => 0;
            public int ChooseRewardRelic(string classId, IReadOnlyList<string> owned, string[] choices) => 0;
        }

        [Test]
        public void QueueEmergency_IsSimulationErrorAndDoesNotAwardReward()
        {
            var data = StageOneBattleSim.Loaded();
            var map = RunMapSession.NewNecRun(data, 2026, false);
            var battle = map.EnterBattle();
            var report = new SimReport();
            var options = new SimOptions { MaxTurns = 30, MaxActions = 20 };
            var method = typeof(RunSimulator).GetMethod("Play", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
            object[] args = { options, data, null, new EmergencyPolicy(), map.Run, map, battle, NodeKind.Battle, report, null, null };
            method.Invoke(null, args);
            Assert.AreEqual("Error", args[9]);
            Assert.AreEqual("simulation_error", args[10]);
            Assert.AreEqual("QueueEmergency", report.Battles.Single().StopReason);
            Assert.IsNull(report.Battles.Single().RewardCard);
            Assert.AreEqual(RunOutcome.InProgress, map.Run.Outcome);
        }

        /// <summary>FIX-04: 대기열 1개로 끝없이 이어지는 Main 연쇄. 예산 1,000에서 비상 중단된다.</summary>
        sealed class BudgetEmergencyPolicy : IBattlePolicy
        {
            public int Executed;
            public string Name => "test";
            public int RejectedPlays => 0;
            public bool HitActionLimit => false;
            public string BlockReason => null;
            public IReadOnlyList<string> Notes => System.Array.Empty<string>();
            public PolicyTally Tally { get; } = new PolicyTally();
            public void BeginBattle() { }
            EffectAction Self() => new EffectAction(BattleActionType.Trigger, "loop", c => { if (++Executed < 100000) c.Queue.EnqueueMain(Self()); });
            public void PlayMainPhase(BattleContext ctx, int maxActions)
            {
                ctx.Queue.EnqueueMain(Self());
                ctx.Queue.Process();
            }
            public int ChooseRewardCard(CardCatalog cards, string classId, IReadOnlyList<string> deck, string[] choices) => 0;
            public int ChooseRewardRelic(string classId, IReadOnlyList<string> owned, string[] choices) => 0;
        }

        [Test]
        public void FIX04_ExecuteBudgetEmergency_IsSimulationErrorOutsideWinRateDenominator()
        {
            var data = StageOneBattleSim.Loaded();
            var map = RunMapSession.NewNecRun(data, 2026, false);
            var battle = map.EnterBattle();
            var report = new SimReport();
            var options = new SimOptions { MaxTurns = 30, MaxActions = 20 };
            var policy = new BudgetEmergencyPolicy();
            var method = typeof(RunSimulator).GetMethod("Play", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
            object[] args = { options, data, null, policy, map.Run, map, battle, NodeKind.Battle, report, null, null };
            method.Invoke(null, args);
            Assert.AreEqual(BattleLimits.MaxExecutePerProcess, policy.Executed, "1,001번째 시도에서 멈춘다");
            Assert.AreEqual("Error", args[9]);
            Assert.AreEqual("simulation_error", args[10]);
            Assert.AreEqual("QueueEmergency", report.Battles.Single().StopReason);
            Assert.IsNull(report.Battles.Single().RewardCard);
            Assert.AreEqual(RunOutcome.InProgress, map.Run.Outcome, "정상 패배가 아니다");
            // 오류 1건은 승패 분모에서 빠지고 오류로 따로 센다 (D-86, FIX-22)
            var assessed = SimBatch.Assess(2, 1, 0, 1);
            Assert.AreEqual(1.0, assessed.Rate);
        }

        [Test]
        public void FIX04_Design18HeaviestBattleSeed_RunsWithoutQueueEmergency()
        {
            // DESIGN-18 전투 누적 최대(1,433건): NEC, 시드 2066, RULE-GREEDY-v1, 기본 메타, 5층 노드 7
            string output = Path.Combine(Path.GetTempPath(), "dl-fix04-" + System.Guid.NewGuid().ToString("N") + ".json");
            var report = new RunSimulator().Run(new SimOptions
            {
                ClassId = "NEC", Seed = 2066, BaseSeed = 2026, RunIndex = 40, Scope = "floor", MaxFloor = 5, MaxTurns = 30,
                MaxActions = SimBot.DefaultActionCap, Policy = PolicyFactory.OfficialPolicyV1, OutputPath = output
            });
            Assert.AreNotEqual("simulation_error", report.Reason);
            Assert.IsFalse(report.Battles.Any(b => b.StopReason == "QueueEmergency"));
            Assert.IsTrue(report.Battles.Any(b => b.Floor == 5 && b.Node == 7), "DESIGN-18 최대 누적 전투까지 진행한다");
        }
        [TestCase("NEC", 4, 80, "NEU_MON_002")]
        // ELE 종료 HP 72: 시드 2026 첫 전투는 5턴이고 틱은 4번이다. D-90으로 틱이 2, 2, 2, 2(합 8)이라 예전 2+3+4+5=14보다 6 높다. 66+6=72.
        [TestCase("ELE", 5, 72, "NEU_ACT_002")]
        [TestCase("BEA", 5, 80, "NEU_ACT_002")]
        [TestCase("HOL", 7, 85, "NEC_ACT_002")]
        public void NecBot_Seed2026FirstBattle_MatchesExistingResult(string classId, int turns, int hp, string reward)
        {
            var report = Run(classId, "battle", "nec-bot");
            Assert.AreEqual("nec-bot", report.Policy);
            Assert.AreEqual("ScopeCompleted", report.Status);
            Assert.IsNull(report.Reason);
            Assert.AreEqual("F1-N2", report.Run.NextNode);
            Assert.AreEqual(1, report.Battles.Count);
            Assert.AreEqual(turns, report.Battles[0].Turns);
            Assert.AreEqual(hp, report.Battles[0].HpEnd);
            Assert.AreEqual("Victory", report.Battles[0].Outcome);
            Assert.AreEqual(reward, report.Battles[0].RewardCard);
        }

        [TestCase("NEC")]
        [TestCase("ELE")]
        [TestCase("BEA")]
        [TestCase("HOL")]
        public void CommonV1_FirstBattle_FinishesWithoutIllegalPlay(string classId)
        {
            var report = Run(classId, "battle", "common-v1");
            Assert.AreEqual("common-v1", report.Policy);
            Assert.That(report.Status, Is.EqualTo("ScopeCompleted").Or.EqualTo("Defeat"));
            if (report.Status == "Defeat")
                Assert.That(report.Reason, Is.EqualTo("HPDepleted").Or.EqualTo("CoreTurnLimit").Or.EqualTo("RulesDefeat"));
            else
            {
                Assert.IsNull(report.Reason);
                Assert.AreEqual("F1-N2", report.Run.NextNode);
                Assert.AreEqual("Victory", report.Battles[0].Outcome);
            }
            Assert.AreEqual(Run(classId, "battle", "common-v1").ToJson(), report.ToJson());
        }

        [Test]
        public void CommonV1_ActionBudget_StopsWithoutForcingVictory()
        {
            var report = Run("NEC", "battle", "common-v1", maxActions: 1);
            Assert.AreEqual("Stopped", report.Status);
            Assert.AreEqual("ActionBudget", report.Reason);
            Assert.AreEqual("ActionBudget", report.Battles[0].StopReason);
        }

        [Test]
        public void UnknownPolicy_IsRejected()
        {
            string path = TempOutput();
            try
            {
                var options = SimOptions.Parse(new[] { "--class", "NEC", "--seed", "2026", "--scope", "battle", "--policy", "nope", "--output", path }, out string error);
                Assert.IsNull(options);
                Assert.That(error, Does.Contain("정책"));
            }
            finally { Cleanup(path); }
        }

        [Test]
        public void RewardChoice_NecBotStaysFirst_CommonPrefersClassCard()
        {
            var cards = StageOneBattleSim.Loaded().Cards;
            var choices = new[] { "NEC_MON_001", "ELE_MON_001" };
            var nec = PolicyFactory.Create("nec-bot", "ELE", 2026);
            var common = PolicyFactory.Create("common-v1", "ELE", 2026);
            Assert.AreEqual("ele-v1", PolicyFactory.Create("class-v1", "ELE", 2026).Name);
            Assert.AreEqual(0, nec.ChooseRewardCard(cards, "ELE", new string[0], choices));
            Assert.AreEqual(1, common.ChooseRewardCard(cards, "ELE", new string[0], choices));
            Assert.AreEqual(0, nec.ChooseRewardRelic("NEC", new string[0], new[] { "REL_ABYSS_HEART", "REL_BLOOD_CHALICE" }));
        }

        [TestCase("NEC", "REL_BLOOD_CHALICE", 80)]
        [TestCase("ELE", "REL_CORRUPT_CHALICE", 80)]
        [TestCase("BEA", "REL_ABYSS_HEART", 80)]
        [TestCase("HOL", "REL_FORBIDDEN_CANDLE", 85)]
        public void ClassStrategy_UsesStartDeckAndRelic(string classId, string relic, int hp)
        {
            Assert.AreEqual(relic, ClassSelectionFlow.StartRelic(classId));
            Assert.AreEqual(hp, ClassSelectionFlow.StartHp(classId));
            Assert.AreEqual(10, ClassSelectionFlow.StartDeck(classId).Count);
            var meta = MetaSaveDTO.New();
            if (classId != "NEC") meta.UnlockedClasses.Add(classId);
            var run = ClassSelectionFlow.StartNewRun("SIM-CLASS", 2026, classId, meta);
            Assert.AreEqual(relic, run.Relics.Single());
            CollectionAssert.AreEqual(ClassSelectionFlow.StartDeck(classId).ToArray(), run.Deck.Select(c => c.CardId).ToArray());
        }

        [Test]
        public void ClassStrategy_ElePlaysBurnBeforeSummon_CommonSummons()
        {
            var ele = Scripted(new[] { "ELE_SKL_001", "ELE_MON_001" }, 80, "REL_CORRUPT_CHALICE", false, null);
            var common = Scripted(new[] { "ELE_SKL_001", "ELE_MON_001" }, 80, "REL_CORRUPT_CHALICE", false, null);
            PlayOne(ele, "ele-v1", "ELE");
            PlayOne(common, "common-v1", "ELE");
            Assert.IsFalse(InHand(ele, "ELE_SKL_001"));
            Assert.IsTrue(InHand(ele, "ELE_MON_001"));
            Assert.IsTrue(InHand(common, "ELE_SKL_001"));
            Assert.IsFalse(InHand(common, "ELE_MON_001"));
        }

        [Test]
        public void ClassStrategy_NecPlaysBloodRiteWhenCrystalIsShort_CommonSummons()
        {
            var nec = Scripted(new[] { "NEC_ACT_001", "NEC_MON_001", "NEC_MON_011" }, 80, null, true, 2);
            var common = Scripted(new[] { "NEC_ACT_001", "NEC_MON_001", "NEC_MON_011" }, 80, null, true, 2);
            PlayOne(nec, "nec-v1", "NEC");
            PlayOne(common, "common-v1", "NEC");
            Assert.IsFalse(InHand(nec, "NEC_ACT_001"));
            Assert.IsTrue(InHand(nec, "NEC_MON_001"));
            Assert.IsTrue(InHand(common, "NEC_ACT_001"));
            Assert.IsFalse(InHand(common, "NEC_MON_001"));
        }

        [Test]
        public void ClassStrategy_HolHealsHurtPlayerBoard_CommonSummons()
        {
            var hol = Scripted(new[] { "HOL_SKL_001", "ELE_MON_001" }, 40, "REL_FORBIDDEN_CANDLE", true, null);
            var common = Scripted(new[] { "HOL_SKL_001", "ELE_MON_001" }, 40, "REL_FORBIDDEN_CANDLE", true, null);
            PlayOne(hol, "hol-v1", "HOL");
            PlayOne(common, "common-v1", "HOL");
            Assert.IsFalse(InHand(hol, "HOL_SKL_001"));
            Assert.IsTrue(InHand(hol, "ELE_MON_001"));
            Assert.IsTrue(InHand(common, "HOL_SKL_001"));
            Assert.IsFalse(InHand(common, "ELE_MON_001"));
        }

        [Test]
        public void ClassStrategy_BeaRoarsWhenAllyExists_CommonSummons()
        {
            var bea = Scripted(new[] { "BEA_SKL_001", "ELE_MON_001" }, 80, "REL_ABYSS_HEART", true, null);
            var common = Scripted(new[] { "BEA_SKL_001", "ELE_MON_001" }, 80, "REL_ABYSS_HEART", true, null);
            PlayOne(bea, "bea-v1", "BEA");
            PlayOne(common, "common-v1", "BEA");
            Assert.IsFalse(InHand(bea, "BEA_SKL_001"));
            Assert.IsTrue(InHand(bea, "ELE_MON_001"));
            Assert.IsTrue(InHand(common, "BEA_SKL_001"));
            Assert.IsFalse(InHand(common, "ELE_MON_001"));
        }

        [TestCase("greedy")]
        [TestCase("random")]
        public void GreedyAndRandom_EvaluationDoesNotChangeState(string policyName)
        {
            var idle = Scripted(new[] { "NEC_ACT_001", "NEC_MON_001", "ELE_SKL_001" }, 80, null, true, null);
            var probed = Scripted(new[] { "NEC_ACT_001", "NEC_MON_001", "ELE_SKL_001" }, 80, null, true, null);
            var policy = (HeuristicPolicy)PolicyFactory.Create(policyName, "NEC", 2026);
            Assert.IsTrue(policy.EvaluationLeavesState(probed, out int legal));
            Assert.Greater(legal, 0);
            Assert.AreEqual(idle.Random.NextUInt(), probed.Random.NextUInt());
            Assert.AreEqual(idle.Player.CurrentCrystal, probed.Player.CurrentCrystal);
            Assert.AreEqual(idle.Player.CurrentHP, probed.Player.CurrentHP);
        }

        [TestCase("greedy", "NEC")]
        [TestCase("greedy", "ELE")]
        [TestCase("greedy", "BEA")]
        [TestCase("greedy", "HOL")]
        [TestCase("random", "NEC")]
        [TestCase("random", "ELE")]
        [TestCase("random", "BEA")]
        [TestCase("random", "HOL")]
        public void GreedyAndRandom_FirstBattle_ReplaysWithoutIllegalStop(string policy, string classId)
        {
            var once = Run(classId, "battle", policy);
            var twice = Run(classId, "battle", policy);
            Assert.AreEqual(once.ToJson(), twice.ToJson());
            Assert.That(once.Status, Is.EqualTo("ScopeCompleted").Or.EqualTo("Defeat"));
            if (once.Status == "Defeat")
                Assert.That(once.Reason, Is.EqualTo("HPDepleted").Or.EqualTo("CoreTurnLimit").Or.EqualTo("RulesDefeat"));
            else
            {
                Assert.IsNull(once.Reason);
                Assert.AreEqual("Victory", once.Battles[0].Outcome);
            }
        }

        [TestCase("greedy")]
        [TestCase("random")]
        public void GreedyAndRandom_ActionBudget_StopsWithoutVictory(string policy)
        {
            var report = Run("NEC", "battle", policy, maxActions: 1);
            Assert.AreEqual("Stopped", report.Status);
            Assert.AreEqual("ActionBudget", report.Reason);
            Assert.AreNotEqual("Victory", report.Battles[0].Outcome);
        }

        [TestCase("greedy")]
        [TestCase("random")]
        public void GreedyAndRandom_RepeatBatch_Replays(string policy)
        {
            Assert.AreEqual(BatchText(policy), BatchText(policy));
        }

        [TestCase("nec-v1", "NEC")]
        [TestCase("ele-v1", "ELE")]
        [TestCase("bea-v1", "BEA")]
        [TestCase("hol-v1", "HOL")]
        public void ClassStrategy_SameSeed_ReplaysFirstBattle(string policy, string classId)
        {
            Assert.AreEqual(Run(classId, "battle", policy).ToJson(), Run(classId, "battle", policy).ToJson());
        }

        [Test]
        public void CommonV1_FusesWhenFieldIsFull_AndRefusesWithoutCharge()
        {
            var loaded = StageOneBattleSim.Loaded();
            var withCharge = FullField(loaded, 1);
            var policy = (HeuristicPolicy)PolicyFactory.Create("common-v1", "NEC", 1);
            policy.BeginBattle();
            policy.PlayMainPhase(withCharge, 8);
            Assert.AreEqual(0, policy.RejectedPlays);
            Assert.IsNull(policy.BlockReason);
            Assert.GreaterOrEqual(withCharge.FusionHistory.Count, 1);
            Assert.AreNotEqual(BattleState.WaitingDiscard, withCharge.State);
            Assert.AreNotEqual(BattleState.WaitingReplace, withCharge.State);

            var noCharge = FullField(loaded, 0);
            var blocked = PolicyFactory.Create("common-v1", "NEC", 1);
            blocked.BeginBattle();
            blocked.PlayMainPhase(noCharge, 8);
            Assert.AreEqual(0, blocked.RejectedPlays);
            Assert.AreEqual(0, noCharge.FusionHistory.Count);
        }

        [TestCase("common-v1")]
        [TestCase("greedy")]
        [TestCase("random")]
        public void Policies_DoNotConsumeBattleRandomWhenOnlyChoosing(string policyName)
        {
            var idle = CommandOnly();
            var played = CommandOnly();
            var policy = PolicyFactory.Create(policyName, "NEC", 99);
            policy.BeginBattle();
            policy.PlayMainPhase(played, 5);
            Assert.AreEqual(0, policy.RejectedPlays, policy.BlockReason);
            Assert.AreEqual(idle.Random.NextUInt(), played.Random.NextUInt());
        }

        [Test]
        public void RandomPolicy_SameSeed_ReplaysFirstBattle()
        {
            string once = PlayDirect("random", "BEA");
            string twice = PlayDirect("random", "BEA");
            Assert.AreEqual(once, twice);
        }

        [TestCase("NEC")]
        [TestCase("ELE")]
        [TestCase("BEA")]
        [TestCase("HOL")]
        public void CommonV1_DirectBattle_ResolvesWaitsAndRejectsNothing(string classId)
        {
            var loaded = StageOneBattleSim.Loaded();
            var meta = MetaSaveDTO.New();
            if (classId != "NEC") meta.UnlockedClasses.Add(classId);
            var run = ClassSelectionFlow.StartNewRun("SIM-POLICY", 2026, classId, meta);
            var ctx = RunBattle.Start(run, loaded);
            var policy = PolicyFactory.Create("common-v1", classId, 2026);
            policy.BeginBattle();
            int guard = 0;
            while (ctx.Outcome == BattleOutcome.None && guard++ < 40)
            {
                ctx.StartPlayerTurn();
                if (ctx.Outcome != BattleOutcome.None) break;
                policy.PlayMainPhase(ctx, 40);
                Assert.AreEqual(0, policy.RejectedPlays, policy.BlockReason + " " + string.Join(";", policy.Notes));
                Assert.IsNull(policy.BlockReason);
                Assert.AreNotEqual(BattleState.WaitingDiscard, ctx.State);
                Assert.AreNotEqual(BattleState.WaitingReplace, ctx.State);
                ctx.EndPlayerTurn();
            }
            Assert.AreNotEqual(BattleOutcome.None, ctx.Outcome);
        }

        static string PlayDirect(string policyName, string classId)
        {
            var loaded = StageOneBattleSim.Loaded();
            var meta = MetaSaveDTO.New();
            if (classId != "NEC") meta.UnlockedClasses.Add(classId);
            var run = ClassSelectionFlow.StartNewRun("SIM-REPLAY", 2026, classId, meta);
            var ctx = RunBattle.Start(run, loaded);
            var policy = PolicyFactory.Create(policyName, classId, 2026);
            policy.BeginBattle();
            int guard = 0;
            while (ctx.Outcome == BattleOutcome.None && guard++ < 40)
            {
                ctx.StartPlayerTurn();
                if (ctx.Outcome != BattleOutcome.None) break;
                policy.PlayMainPhase(ctx, 40);
                ctx.EndPlayerTurn();
            }
            return ctx.Outcome + ":" + ctx.Turn + ":" + ctx.Player.CurrentHP + ":" + ctx.MetaCardsPlayed + ":" + ctx.MetaSacrifices + ":" + ctx.FusionHistory.Count;
        }

        [Test]
        public void OfficialFusion_UsesFixedRecipeAndNumericPairWithoutChangingStateOrRng()
        {
            var data = StageOneBattleSim.Loaded();
            BattleContext Prepare()
            {
                var ctx = new BattleContext(47) { Cards = data.Cards, Fusion = new FusionCatalog() };
                var cards = new[] { 10, 8, 2 }.Select(id => data.Cards.Get("NEC_MON_001").CreateCard(id, false));
                ctx.Player = new RuntimePlayer("P", 80, new RuntimeDeck(cards.ToList(), ctx.Random, shuffle: false));
                ctx.Player.FreeFusionAvailable = true;
                ctx.StartPlayerTurn();
                return ctx;
            }
            var battle = Prepare();
            var control = Prepare();
            Assert.IsNull(HeuristicPolicy.SelectOfficialFusion(battle));
            battle.Fusion.AddFixed("FUS_TEST", "NEC_MON_001", "NEC_MON_001", "NEC_MON_005");
            var selected = HeuristicPolicy.SelectOfficialFusion(battle);
            Assert.IsTrue(selected.HasValue);
            Assert.AreEqual((2, 8), (selected.Value.First.InstanceId, selected.Value.Second.InstanceId));
            Assert.AreEqual(3, battle.Player.Deck.Hand.Count);
            Assert.IsTrue(battle.Player.FreeFusionAvailable);
            Assert.AreEqual(control.Random.NextUInt(), battle.Random.NextUInt());
            Assert.IsTrue(battle.Fuse(selected.Value.First, selected.Value.Second).Ok);
            Assert.IsFalse(battle.Player.FreeFusionAvailable);
        }

        static BattleContext FullField(GameDataLoadResult loaded, int charge)
        {
            var ctx = new BattleContext(1)
            {
                Cards = loaded.Cards,
                Fusion = loaded.Fusion,
                EnemyKits = loaded.EnemyKits
            };
            int id = 0;
            var cards = new[] { "NEC_MON_001", "NEC_MON_001" }.Select(cardId => ctx.Cards.Get(cardId).CreateCard(++id, false)).ToList();
            ctx.Player = new RuntimePlayer("P", 80, new RuntimeDeck(cards, ctx.Random, shuffle: false)) { FusionCharge = charge };
            for (int i = 0; i < 3; i++)
            {
                var token = MonsterFactory.Token(10, 1, 0);
                Assert.AreEqual(SummonResult.Placed, ctx.Field.TrySummonAlly(token, (SlotPosition)i, ctx));
            }
            ctx.Queue.Process();
            Assert.IsTrue(ctx.Field.PlaceEnemy(new RuntimeEnemy("E1", "ENE_TEST", 80, 1, 0, false), SlotPosition.Front, ctx));
            ctx.StartPlayerTurn();
            return ctx;
        }

        static void PlayOne(BattleContext ctx, string policyName, string classId)
        {
            var policy = PolicyFactory.Create(policyName, classId, 2026);
            policy.BeginBattle();
            policy.PlayMainPhase(ctx, 1);
            Assert.AreEqual(0, policy.RejectedPlays, policy.BlockReason);
            Assert.IsNull(policy.BlockReason);
        }

        static bool InHand(BattleContext ctx, string cardId) => ctx.Player.Deck.Hand.Any(c => c.CardId == cardId);

        static BattleContext Scripted(string[] ids, int hp, string relic, bool ally, int? crystal)
        {
            var loaded = StageOneBattleSim.Loaded();
            var ctx = new BattleContext(7)
            {
                Cards = loaded.Cards,
                Fusion = loaded.Fusion,
                EnemyKits = loaded.EnemyKits
            };
            int id = 0;
            var cards = ids.Select(cardId => ctx.Cards.Get(cardId).CreateCard(++id, false)).ToList();
            ctx.Player = new RuntimePlayer("P", 80, new RuntimeDeck(cards, ctx.Random, shuffle: false)) { CurrentHP = hp };
            if (relic != null) ctx.Relics.Add(relic);
            if (ally)
            {
                Assert.AreEqual(SummonResult.Placed, ctx.Field.TrySummonAlly(MonsterFactory.Token(4, 1, 0), SlotPosition.Front, ctx));
                ctx.Queue.Process();
            }
            Assert.IsTrue(ctx.Field.PlaceEnemy(new RuntimeEnemy("E1", "ENE_TEST", 40, 1, 0, false), SlotPosition.Front, ctx));
            ctx.StartPlayerTurn();
            if (crystal.HasValue) ctx.Player.CurrentCrystal = crystal.Value;
            return ctx;
        }

        static BattleContext CommandOnly()
        {
            var loaded = StageOneBattleSim.Loaded();
            var ctx = new BattleContext(4)
            {
                Cards = loaded.Cards,
                Fusion = loaded.Fusion,
                EnemyKits = loaded.EnemyKits
            };
            ctx.Player = new RuntimePlayer("P", 80, new RuntimeDeck(new List<RuntimeCard>(), ctx.Random, shuffle: false));
            Assert.AreEqual(SummonResult.Placed, ctx.Field.TrySummonAlly(MonsterFactory.Token(8, 2, 0), SlotPosition.Front, ctx));
            ctx.Queue.Process();
            Assert.IsTrue(ctx.Field.PlaceEnemy(new RuntimeEnemy("E1", "ENE_TEST", 40, 1, 0, false), SlotPosition.Front, ctx));
            ctx.StartPlayerTurn();
            return ctx;
        }

        static string BatchText(string policy)
        {
            string path = TempOutput();
            try
            {
                var options = SimOptions.Parse(new[]
                {
                    "--class", "ALL", "--seed", "2026", "--count", "2", "--scope", "battle",
                    "--policy", policy, "--output", path
                }, out string error);
                Assert.IsNull(error, error);
                var batch = SimBatch.Execute(options);
                var text = new System.Text.StringBuilder();
                text.Append(batch.Totals());
                foreach (var run in batch.Runs) text.Append('\n').Append(run.ToJson());
                Assert.AreEqual(8, batch.Runs.Count);
                Assert.AreEqual(0, batch.Runs.Count(r => r.Status == "Error" || r.Status == "Stopped"));
                return text.ToString();
            }
            finally { Cleanup(path); }
        }

        [Test]
        public void Watch_CountsOneSacrificeDeath()
        {
            var ctx = Scripted(new[] { "NEC_ACT_001", "NEC_MON_001", "NEC_MON_011" }, 80, null, true, 2);
            var watch = BattleWatch.Attach(ctx);
            var policy = PolicyFactory.Create("nec-v1", "NEC", 2026);
            policy.BeginBattle();
            policy.PlayMainPhase(ctx, 1);
            Assert.AreEqual(0, policy.RejectedPlays);
            Assert.AreEqual(1, ctx.MetaSacrifices);
            Assert.AreEqual(1, watch.AllySacrificeDeaths);
            Assert.AreEqual(0, watch.AllyDeaths);
            Assert.AreEqual(0, ctx.MetaNonSacrificeAllyDeaths);
            watch.Note("[Queue] trigger depth 9 > 8, dropped Damage");
            watch.Note("[Queue] EMERGENCY: queue count");
            Assert.IsTrue(watch.TriggerDropped);
            Assert.IsTrue(watch.QueueEmergency);
        }

        [Test]
        public void Metrics_DoNotChangeNecBotResult_AndLeaveCardCountsUnknown()
        {
            var plain = Run("NEC", "battle", "nec-bot");
            var measured = Run("NEC", "battle", "nec-bot", metrics: true);
            var metrics = measured.Metrics;
            measured.Metrics = null;
            Assert.AreEqual(plain.ToJson(), measured.ToJson());
            Assert.IsFalse(metrics.Battles[0].CardPlaysKnown);
            Assert.AreEqual(0, metrics.Battles[0].Played.Count);
            Assert.IsNull(metrics.Battles[0].SummonCardPlays);
            Assert.AreEqual(plain.Battles[0].SacrificeCount, metrics.Battles[0].Sacrifices);
            Assert.AreEqual(plain.Battles[0].FusionCount, metrics.Battles[0].Fusions);
            Assert.AreEqual(plain.Battles[0].NetHp, metrics.Battles[0].NetHp);
            Assert.AreEqual(plain.Battles[0].SacrificeCount, metrics.Battles[0].AllySacrificeDeaths);
            Assert.That(metrics.OwnedRelics, Does.Contain("REL_BLOOD_CHALICE"));
        }

        [Test]
        public void Metrics_CommonV1_CardUsesMatchCoreCount()
        {
            var report = Run("NEC", "battle", "common-v1", metrics: true);
            var battle = report.Battles[0];
            var metrics = report.Metrics.Battles[0];
            Assert.IsTrue(metrics.CardPlaysKnown);
            Assert.AreEqual(battle.CardsPlayed, metrics.Played.Values.Sum());
            Assert.AreEqual(0, metrics.Failed.Values.Sum());
            Assert.AreEqual(battle.SacrificeCount, metrics.Sacrifices);
            Assert.AreEqual(battle.SacrificeCount, metrics.AllySacrificeDeaths);
            Assert.AreEqual(battle.FusionCount, metrics.Fusions);
            Assert.Greater(metrics.EnemyDeaths, 0);
            Assert.Greater(metrics.SummonCardPlays.Value, 0);
            Assert.IsFalse(metrics.QueueEmergency);
            Assert.IsFalse(metrics.ActionLimit);
        }

        [Test]
        public void Metrics_ActionLimit_IsRecorded()
        {
            var report = Run("NEC", "battle", "common-v1", maxActions: 1, metrics: true);
            Assert.AreEqual("ActionBudget", report.Reason);
            Assert.IsTrue(report.Metrics.Battles[0].ActionLimit);
        }

        [Test]
        public void Metrics_CsvAddsColumns_DefaultCsvDoesNot()
        {
            string dir = Path.Combine(Path.GetTempPath(), "dl-metrics-" + System.Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                string json = Path.Combine(dir, "out.json");
                string csv = Path.Combine(dir, "out.csv");
                var plain = SimOptions.Parse(new[] { "--class", "NEC", "--seed", "2026", "--scope", "battle", "--policy", "nec-bot", "--output", json, "--csv", csv }, out string error);
                Assert.IsNull(error, error);
                var batch = new SimBatch { Scope = plain.Scope, MaxFloor = plain.MaxFloor, SeedStart = plain.Seed, Count = 1, Policy = plain.Policy };
                batch.Runs.Add(new RunSimulator().Run(plain));
                batch.WriteCsv(csv);
                string text = File.ReadAllText(csv);
                Assert.That(text, Does.StartWith("classId,runs,completed,completedRate,victories,runClearRate,defeats,stopped,errors,denominator,avgNodes,avgFloor,avgTurns,avgNetHp,avgEndHp,avgCardsPlayed,avgSacrifices,avgFusions,concentratedNode,reasons"));
                Assert.That(text, Does.Not.Contain("sumEnemyDeaths"));
                Assert.That(text, Does.Not.Contain("sumDirectDamage"));

                var measuredOptions = SimOptions.Parse(new[] { "--class", "NEC", "--seed", "2026", "--scope", "battle", "--policy", "common-v1", "--metrics", "--output", json, "--csv", csv }, out error);
                Assert.IsNull(error, error);
                var measured = new SimBatch { Scope = measuredOptions.Scope, MaxFloor = measuredOptions.MaxFloor, SeedStart = measuredOptions.Seed, Count = 1, Policy = "common-v1" };
                measured.Runs.Add(new RunSimulator().Run(measuredOptions));
                measured.WriteCsv(csv);
                string with = File.ReadAllText(csv);
                Assert.That(with, Does.Contain("sumEnemyDeaths"));
                Assert.That(with, Does.Contain("cardPlays,sumDirectDamage,sumHeal,sumOverheal,sumTokenSummons,sumRevives,sumUnattributedDamage,cardDamage"));
                Assert.That(with, Does.Contain("NEC_"));
            }
            finally
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        }

        [Test]
        public void Metrics_SeparatesDirectDamageHealOverhealAndCardCredit()
        {
            var loaded = StageOneBattleSim.Loaded();
            var ctx = new BattleContext(3)
            {
                Cards = loaded.Cards,
                Fusion = loaded.Fusion,
                EnemyKits = loaded.EnemyKits
            };
            var card = loaded.Cards.Get("ELE_ACT_002").CreateCard(1, false);
            ctx.Player = new RuntimePlayer("P", 40, new RuntimeDeck(new List<RuntimeCard> { card }, ctx.Random, shuffle: false))
            {
                CurrentHP = 30
            };
            Assert.IsTrue(ctx.Field.PlaceEnemy(new RuntimeEnemy("E1", "ENE_TEST", 40, 1, 0, false), SlotPosition.Front, ctx));
            ctx.StartPlayerTurn();
            var played = ctx.Player.Deck.Hand.Single(c => c.CardId == "ELE_ACT_002");
            Assert.AreEqual(PlayResult.Ok, ctx.PlayCard(played, null));
            ctx.Queue.Process();
            // 카드 피해 5, 앞줄 DEF 1 → max(1, floor(5-1)) = 4. 화상 추가 없음.
            Assert.AreEqual(36, ctx.Enemies[0].CurrentHP);
            Assert.AreEqual(4, ctx.MetaCardDamage["ELE_ACT_002"]);
            Assert.AreEqual(0, ctx.MetaUnattributedDamage);

            var ally = new RuntimeMonster("A", "ALLY", 20, 6, 0, null);
            new DamageAction { Source = ally, Target = ctx.Enemies[0], BaseDamage = 6, IsAttack = true }.Execute(ctx);
            // 소환수 공격 6, DEF 1 → 5. 카드에 넣지 않는다.
            Assert.AreEqual(31, ctx.Enemies[0].CurrentHP);
            Assert.AreEqual(5, ctx.MetaUnattributedDamage);
            Assert.AreEqual(4, ctx.MetaCardDamage["ELE_ACT_002"]);

            new DamageAction { Target = ctx.Enemies[0], BaseDamage = 3, IsStatusTick = true, DotType = StatusType.Burn }.Execute(ctx);
            Assert.AreEqual(28, ctx.Enemies[0].CurrentHP);
            Assert.AreEqual(3, ctx.MetaBurnDamage);
            Assert.AreEqual(4, ctx.MetaCardDamage["ELE_ACT_002"]);
            Assert.AreEqual(5, ctx.MetaUnattributedDamage);

            new DamageAction { Source = ctx.Enemies[0], Target = ctx.Player, BaseDamage = 9 }.Execute(ctx);
            Assert.AreEqual(21, ctx.Player.CurrentHP);
            ctx.Player.Shield = 4;
            new DamageAction { Source = ctx.Enemies[0], Target = ctx.Player, BaseDamage = 9 }.Execute(ctx);
            // 9 중 보호막 4, HP 손실 5. 누적 직접 피해 9+5.
            Assert.AreEqual(16, ctx.Player.CurrentHP);
            Assert.AreEqual(14, ctx.MetaPlayerDirectDamage);

            ctx.Heal(ctx.Player, 50);
            Assert.AreEqual(40, ctx.Player.CurrentHP);
            Assert.AreEqual(24, ctx.MetaPlayerHeal);
            Assert.AreEqual(26, ctx.MetaPlayerOverheal);

            new DamageAction { Target = ctx.Player, BaseDamage = 2, IsStatusTick = true, DotType = StatusType.Burn }.Execute(ctx);
            Assert.AreEqual(38, ctx.Player.CurrentHP);
            Assert.AreEqual(16, ctx.MetaPlayerDirectDamage);
            Assert.AreEqual(3, ctx.MetaBurnDamage);
            Assert.AreEqual(8, ctx.Player.CurrentHP - 30);
            Assert.AreEqual(ctx.Player.CurrentHP, 30 - ctx.MetaPlayerDirectDamage + ctx.MetaPlayerHeal);

            Assert.AreEqual(SummonResult.Placed, ctx.Field.TrySummonAlly(MonsterFactory.Token(4, 1, 0), SlotPosition.Back, ctx));
            ctx.Queue.Process();
            Assert.AreEqual(1, ctx.MetaTokenSummons);
            var body = loaded.Cards.Get("NEC_MON_001").CreateCard(2, false);
            var monster = new RuntimeMonster("M", "NEC_MON_001", 10, 3, 1, body);
            Assert.AreEqual(SummonResult.Placed, ctx.Field.TrySummonAlly(monster, SlotPosition.Middle, ctx));
            ctx.Queue.Process();
            Assert.AreEqual(1, ctx.MetaTokenSummons, "몬스터 카드 소환은 토큰 수가 아니다");
        }

        [Test]
        public void Metrics_Revive_CountsSuccessfulRestoreOnly()
        {
            var loaded = StageOneBattleSim.Loaded();
            var ctx = new BattleContext(5)
            {
                Cards = loaded.Cards,
                Fusion = loaded.Fusion,
                EnemyKits = loaded.EnemyKits
            };
            var monsterCard = loaded.Cards.Get("NEC_MON_001").CreateCard(1, false);
            var revive = loaded.Cards.Get("HOL_SKL_004").CreateCard(2, false);
            ctx.Player = new RuntimePlayer("P", 40, new RuntimeDeck(new List<RuntimeCard> { monsterCard, revive }, ctx.Random, shuffle: false));
            Assert.IsTrue(ctx.Field.PlaceEnemy(new RuntimeEnemy("E1", "ENE_TEST", 30, 1, 0, false), SlotPosition.Front, ctx));
            ctx.StartPlayerTurn();
            var summon = ctx.Player.Deck.Hand.Single(c => c.CardId == "NEC_MON_001");
            Assert.AreEqual(PlayResult.Ok, ctx.PlayCard(summon, null, SlotPosition.Front));
            ctx.Queue.Process();
            var ally = ctx.Allies.Single();
            Assert.AreEqual(10, ally.CurrentHP);
            new DamageAction { Source = ctx.Enemies[0], Target = ally, BaseDamage = 40 }.Execute(ctx);
            ctx.Queue.Process();
            Assert.IsTrue(ally.IsDead);
            Assert.AreEqual(0, ctx.MetaRevives);
            ctx.Player.CurrentCrystal = 3;
            var prayer = ctx.Player.Deck.Hand.Single(c => c.CardId == "HOL_SKL_004");
            Assert.AreEqual(PlayResult.Ok, ctx.PlayCard(prayer, ally));
            ctx.Queue.Process();
            // 최대 HP 10 × 0.5, 올림, 최소 1 → 5.
            Assert.AreEqual(1, ctx.MetaRevives);
            Assert.IsFalse(ally.IsDead);
            Assert.AreEqual(5, ally.CurrentHP);
            Assert.IsFalse(ctx.TryReviveAlly(ally, 5, true));
            Assert.AreEqual(1, ctx.MetaRevives);
        }

        [Test]
        public void Metrics_FloorAndNodeSums_MatchBattles()
        {
            var metrics = new SimMetrics();
            metrics.Battles.Add(new BattleMetrics
            {
                Floor = 1, Node = 2, PlayerDirectDamage = 4, PlayerHeal = 1, PlayerOverheal = 2,
                CardDamage = { ["A"] = 3 }
            });
            metrics.Battles.Add(new BattleMetrics
            {
                Floor = 1, Node = 3, PlayerDirectDamage = 6, PlayerHeal = 3, PlayerOverheal = 0,
                CardDamage = { ["A"] = 5, ["B"] = 1 }
            });
            metrics.Battles.Add(new BattleMetrics
            {
                Floor = 2, Node = 1, PlayerDirectDamage = 1, PlayerHeal = 0, PlayerOverheal = 4
            });
            var text = new System.Text.StringBuilder();
            metrics.AppendJson(text);
            string json = text.ToString();
            Assert.That(json, Does.Contain("\"directDamage\": 11"));
            Assert.That(json, Does.Contain("\"heal\": 4"));
            Assert.That(json, Does.Contain("\"overheal\": 6"));
            Assert.That(json, Does.Contain("\"A\": 8"));
            Assert.That(json, Does.Contain("\"B\": 1"));
            Assert.That(json, Does.Contain("\"floor\": 1, \"directDamage\": 10, \"heal\": 4, \"overheal\": 2"));
            Assert.That(json, Does.Contain("\"floor\": 2, \"directDamage\": 1, \"heal\": 0, \"overheal\": 4"));
            Assert.That(json, Does.Contain("\"floor\": 1, \"node\": 2, \"directDamage\": 4, \"heal\": 1, \"overheal\": 2"));
            Assert.That(json, Does.Contain("\"floor\": 1, \"node\": 3, \"directDamage\": 6, \"heal\": 3, \"overheal\": 0"));
            Assert.That(json, Does.Not.Contain("\"directDamage\": null"));
        }

        [Test]
        public void Metrics_RunHpIdentity_HoldsOnFirstBattle()
        {
            var report = Run("NEC", "battle", "nec-bot", metrics: true);
            var battle = report.Battles[0];
            var metrics = report.Metrics.Battles[0];
            Assert.AreEqual(battle.HpEnd - battle.HpStart, battle.NetHp);
            Assert.AreEqual(battle.HpEnd, battle.HpStart - metrics.PlayerDirectDamage + metrics.PlayerHeal);
            string json = report.ToJson();
            Assert.That(json, Does.Not.Contain("\"directDamage\": null"));
            Assert.That(json, Does.Contain("\"floors\""));
            Assert.That(json, Does.Contain("\"nodes\""));
        }

        [Test]
        public void Metrics_BatchJson_ParsesWhenMeasured()
        {
            string dir = Path.Combine(Path.GetTempPath(), "dl-batch-json-" + System.Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                string json = Path.Combine(dir, "out.json");
                var options = SimOptions.Parse(new[]
                {
                    "--class", "ELE", "--seed", "2026", "--scope", "battle", "--policy", "ele-guard-v1",
                    "--metrics", "--output", json
                }, out string error);
                Assert.IsNull(error, error);
                var batch = SimBatch.Execute(options);
                batch.Write(json);
                string text = File.ReadAllText(json);
                Assert.That(text, Does.Contain("\"measured\""));
                Assert.That(text, Does.Contain("\"directDamage\""));
                System.Text.Json.JsonDocument.Parse(text);
            }
            finally
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        }

        [Test]
        public void EleGuard_PrefersFlameBarrierWhenEnemyWillAttack()
        {
            Assert.IsTrue(PolicyFactory.Known("ele-guard-v1"));
            Assert.AreEqual("ele-v1", PolicyFactory.Resolve("class-v1", "ELE"));
            Assert.AreEqual("ele-guard-v1", PolicyFactory.Create("ele-guard-v1", "ELE", 1).Name);

            var threatened = GuardChoice(true);
            var calm = GuardChoice(false);
            Assert.AreEqual("ELE_ACT_002", PlayedBy("ele-v1", threatened));
            Assert.AreEqual("ELE_SKL_002", PlayedBy("ele-guard-v1", threatened));
            Assert.AreEqual("ELE_ACT_002", PlayedBy("ele-guard-v1", calm));
        }

        static string PlayedBy(string policyName, BattleContext ctx)
        {
            var policy = PolicyFactory.Create(policyName, "ELE", 7);
            policy.BeginBattle();
            policy.PlayMainPhase(ctx, 1);
            Assert.AreEqual(0, policy.RejectedPlays, policy.BlockReason);
            Assert.AreEqual(1, policy.Tally.Played.Count);
            return policy.Tally.Played.Keys.Single();
        }

        static BattleContext GuardChoice(bool attackIntent)
        {
            var loaded = StageOneBattleSim.Loaded();
            var ctx = new BattleContext(11)
            {
                Cards = loaded.Cards,
                Fusion = loaded.Fusion,
                EnemyKits = loaded.EnemyKits
            };
            int id = 0;
            var cards = new[] { "ELE_SKL_002", "ELE_ACT_002" }.Select(cardId => loaded.Cards.Get(cardId).CreateCard(++id, false)).ToList();
            ctx.Player = new RuntimePlayer("P", 80, new RuntimeDeck(cards, ctx.Random, shuffle: false)) { CurrentHP = 70 };
            Assert.IsTrue(ctx.Field.PlaceEnemy(new RuntimeEnemy("E1", "ENE_TEST", 40, 6, 0, false), SlotPosition.Front, ctx));
            ctx.StartPlayerTurn();
            ctx.Player.CurrentHP = 70;
            ctx.Player.CurrentCrystal = 3;
            var intent = attackIntent
                ? new EnemyActionDef { ActionType = "Attack", Value = 8 }
                : new EnemyActionDef { ActionType = "GainShield", Value = 4 };
            ctx.Intents[ctx.Enemies[0]] = new List<EnemyActionDef> { intent };
            return ctx;
        }

        [Test]
        public void SaveFailed_Seed2389_IsLethalEventNotASaveBug()
        {
            var report = Run("HOL", "floor", "random", maxFloor: 5, seed: 2389);
            Assert.AreEqual("Defeat", report.Status, report.Summary());
            Assert.AreEqual("HPDepleted", report.Reason);
            Assert.AreEqual(0, report.Run.Hp);
            Assert.AreEqual("F2-N3", report.Run.NextNode);
        }

        [Test]
        public void RulesDefeat_Seed2037_IsStaleRunHpNotACombatRule()
        {
            var report = Run("BEA", "floor", "greedy", maxFloor: 5, seed: 2037, metrics: true);
            Assert.AreNotEqual("RulesDefeat", report.Reason, report.Summary());
            foreach (var battle in report.Battles)
            {
                if (battle.Outcome != "Defeat") continue;
                Assert.LessOrEqual(battle.HpEnd, 0);
                Assert.AreEqual("HPDepleted", report.Reason);
            }
        }

        [Test]
        public void Count_Allows1000_AndRejects1001()
        {
            string path = TempOutput();
            try
            {
                var ok = SimOptions.Parse(new[] { "--class", "NEC", "--seed", "2026", "--count", "1000", "--scope", "battle", "--output", path }, out string error);
                Assert.IsNull(error, error);
                Assert.AreEqual(1000, ok.Count);
                var bad = SimOptions.Parse(new[] { "--class", "NEC", "--seed", "2026", "--count", "1001", "--scope", "battle", "--output", path }, out error);
                Assert.IsNull(bad);
                Assert.That(error, Does.Contain("1000"));
            }
            finally { Cleanup(path); }
        }

        [Test]
        public void NecBot_Seed2026Floor1_StillSkipsShopPurchases()
        {
            var report = Run("NEC", "floor", "nec-bot");
            Assert.AreEqual("ScopeCompleted", report.Status);
            Assert.IsNull(report.Reason);
            Assert.AreEqual("F2-N1", report.Run.NextNode);
            Assert.AreEqual(80, report.Run.Hp);
            Assert.AreEqual(74, report.Run.Gold);
            Assert.AreEqual(16, report.Run.DeckSize);
            Assert.AreEqual(3, report.Run.RelicCount);
        }

        [Test]
        public void Shop_NecBotLeavesGold_CommonBuysSomething()
        {
            var data = StageOneBattleSim.Loaded();
            var necRun = ShopRun();
            var commonRun = ShopRun();
            string necDir = TempDir();
            string commonDir = TempDir();
            try
            {
                var necStore = new SaveFileStore(necDir, StageOneBattleSim.Loaded());
                var commonStore = new SaveFileStore(commonDir, StageOneBattleSim.Loaded());
                Assert.IsTrue(necStore.SaveRun(RunSave.Capture(necRun, RunSavePhase.Map)));
                Assert.IsTrue(commonStore.SaveRun(RunSave.Capture(commonRun, RunSavePhase.Map)));
                var nec = MapActions.PlayShop(new SimOptions(), data, necStore, PolicyFactory.Create("nec-bot", "NEC", 7), necRun, out string necStatus, out string necReason);
                var common = MapActions.PlayShop(new SimOptions(), data, commonStore, PolicyFactory.Create("common-v1", "NEC", 7), commonRun, out string commonStatus, out string commonReason);
                Assert.IsNull(necStatus, necReason);
                Assert.IsNull(commonStatus, commonReason);
                Assert.AreEqual(500, nec.Gold);
                Assert.AreEqual(necRun.Deck.Count, nec.Deck.Count);
                Assert.AreEqual(0, nec.Relics.Count);
                Assert.AreEqual(0, nec.Consumables.Count);
                Assert.IsNull(nec.Shop);
                Assert.AreEqual(7, nec.Node);
                Assert.Less(common.Gold, 500);
                Assert.IsNull(common.Shop);
                Assert.AreEqual(7, common.Node);
                Assert.Greater(common.Deck.Count + common.Relics.Count + common.Consumables.Count, necRun.Deck.Count);
            }
            finally
            {
                DeleteDir(necDir);
                DeleteDir(commonDir);
            }
        }

        [Test]
        public void Shop_CannotBuyWithoutGold_AndConsumablesFollowRules()
        {
            var data = StageOneBattleSim.Loaded();
            var broke = ShopRun();
            broke.Gold = 0;
            string shopDir = TempDir();
            string healDir = TempDir();
            string purifyDir = TempDir();
            try
            {
                var shop = new SaveFileStore(shopDir, StageOneBattleSim.Loaded());
                Assert.IsTrue(shop.SaveRun(RunSave.Capture(broke, RunSavePhase.Map)));
                var left = MapActions.PlayShop(new SimOptions(), data, shop, PolicyFactory.Create("common-v1", "NEC", 7), broke, out string status, out string reason);
                Assert.IsNull(status, reason);
                Assert.AreEqual(0, left.Gold);
                Assert.AreEqual(broke.Deck.Count, left.Deck.Count);
                Assert.IsNull(left.Shop);

                var hurt = BattleRun();
                hurt.CurrentHp = 40;
                hurt.Consumables.Add("CON_HP_SMALL");
                var heal = new SaveFileStore(healDir, StageOneBattleSim.Loaded());
                var healed = MapActions.UseMapConsumables(heal, data, PolicyFactory.Create("common-v1", "NEC", 1), hurt);
                Assert.AreEqual(55, healed.CurrentHp);
                Assert.AreEqual(0, healed.Consumables.Count);
                var necHurt = BattleRun();
                necHurt.CurrentHp = 40;
                necHurt.Consumables.Add("CON_HP_SMALL");
                var untouched = MapActions.UseMapConsumables(heal, data, PolicyFactory.Create("nec-bot", "NEC", 1), necHurt);
                Assert.AreEqual(40, untouched.CurrentHp);
                Assert.AreEqual(1, untouched.Consumables.Count);

                var cursed = BattleRun();
                cursed.AddCard("CUR_002");
                cursed.Consumables.Add("CON_PURIFY");
                int before = cursed.Deck.Count;
                var purify = new SaveFileStore(purifyDir, StageOneBattleSim.Loaded());
                var cleaned = MapActions.UseMapConsumables(purify, data, PolicyFactory.Create("common-v1", "NEC", 1), cursed);
                Assert.AreEqual(before - 1, cleaned.Deck.Count);
                Assert.IsFalse(cleaned.Deck.Any(c => c.CardId == "CUR_002"));
                Assert.AreEqual(0, cleaned.Consumables.Count);
            }
            finally
            {
                DeleteDir(shopDir);
                DeleteDir(healDir);
                DeleteDir(purifyDir);
            }
        }

        [Test]
        public void EventAndRest_NecSkipsRisk_CommonCanChangeTheRun()
        {
            var data = StageOneBattleSim.Loaded();
            var run = BattleRun();
            Assert.AreEqual(3, MapActions.EventOption(PolicyFactory.Create("nec-bot", "NEC", 1), "EVT_CURSED_CHEST", run, data));
            Assert.AreEqual(2, MapActions.EventOption(PolicyFactory.Create("common-v1", "NEC", 1), "EVT_CURSED_CHEST", run, data));
            Assert.AreEqual(3, MapActions.EventOption(PolicyFactory.Create("common-v1", "NEC", 1), "EVT_DEVIL_PACT", run, data));
            Assert.AreEqual(3, MapActions.EventOption(PolicyFactory.Create("common-v1", "NEC", 1), "EVT_DARK_WAGER", run, data));

            var necEvent = EventRun();
            var commonEvent = EventRun();
            string necDir = TempDir();
            string commonDir = TempDir();
            string restDir = TempDir();
            try
            {
                var necStore = new SaveFileStore(necDir, StageOneBattleSim.Loaded());
                var commonStore = new SaveFileStore(commonDir, StageOneBattleSim.Loaded());
                Assert.IsTrue(necStore.SaveRun(RunSave.Capture(necEvent, RunSavePhase.Map)));
                Assert.IsTrue(commonStore.SaveRun(RunSave.Capture(commonEvent, RunSavePhase.Map)));
                var necMap = new RunMapSession(necEvent, data);
                var commonMap = new RunMapSession(commonEvent, data);
                var necAfter = MapActions.PlayEvent(new SimOptions(), data, necStore, PolicyFactory.Create("nec-bot", "NEC", 1), necEvent, necMap, out bool necForced, out string necStatus, out string necReason);
                var commonAfter = MapActions.PlayEvent(new SimOptions(), data, commonStore, PolicyFactory.Create("common-v1", "NEC", 1), commonEvent, commonMap, out bool commonForced, out string commonStatus, out string commonReason);
                Assert.IsNull(necStatus, necReason);
                Assert.IsNull(commonStatus, commonReason);
                Assert.IsFalse(necForced);
                Assert.IsFalse(commonForced);
                Assert.AreEqual(4, necAfter.Node);
                Assert.AreEqual(4, commonAfter.Node);
                Assert.AreEqual(0, necAfter.Gold);

                var restRun = RestRun();
                int hp = restRun.CurrentHp;
                var restStore = new SaveFileStore(restDir, StageOneBattleSim.Loaded());
                var rested = MapActions.PlayRest(restStore, data, PolicyFactory.Create("common-v1", "NEC", 1), restRun, new RunMapSession(restRun, data), out string restStatus, out string restReason);
                Assert.IsNull(restStatus, restReason);
                Assert.AreEqual(hp, rested.CurrentHp);
                Assert.IsTrue(rested.Deck.Any(c => c.Upgraded));
                Assert.AreEqual(9, rested.Node);
            }
            finally
            {
                DeleteDir(necDir);
                DeleteDir(commonDir);
                DeleteDir(restDir);
            }
        }

        [Test]
        public void FreeFusion_FusesWithoutCharge()
        {
            var loaded = StageOneBattleSim.Loaded();
            var ctx = FullField(loaded, 0);
            ctx.Player.FreeFusionAvailable = true;
            var policy = PolicyFactory.Create("common-v1", "NEC", 1);
            policy.BeginBattle();
            policy.PlayMainPhase(ctx, 8);
            Assert.AreEqual(0, policy.RejectedPlays);
            Assert.GreaterOrEqual(ctx.FusionHistory.Count, 1);
            Assert.IsFalse(ctx.Player.FreeFusionAvailable);
        }

        static RunState ShopRun()
        {
            var run = RunFlow.NewRun("SHOP", 7, "NEC", 80, StageOneBattleSim.NecStartDeck, System.Array.Empty<string>(), mode: RunMode.FiveFloors);
            run.Floor = 3;
            run.StageIndex = 5;
            run.Gold = 500;
            return run;
        }

        static RunState BattleRun()
        {
            var run = RunFlow.NewRun("MAP", 2026, "NEC", 80, StageOneBattleSim.NecStartDeck, System.Array.Empty<string>(), mode: RunMode.FiveFloors);
            run.Floor = 1;
            run.StageIndex = 0;
            return run;
        }

        static RunState EventRun()
        {
            var run = BattleRun();
            run.StageIndex = 2;
            return run;
        }

        static RunState RestRun()
        {
            var run = BattleRun();
            run.StageIndex = 7;
            run.CurrentHp = 75;
            return run;
        }

        static string TempDir()
        {
            string dir = Path.Combine(Path.GetTempPath(), "dl-map-" + System.Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            return dir;
        }

        static void DeleteDir(string dir)
        {
            if (dir != null && Directory.Exists(dir)) Directory.Delete(dir, true);
        }

        [Test]
        public void OfficialGreedy_PrioritizesSurvivalKillLv3SacrificeAttackInOrder()
        {
            var data = StageOneBattleSim.Loaded();

            // 1) HP < 30% (23/80 = 28.75%): Survival beats Kill! (ally already Defending so card survival competes cleanly)
            var lowHp = Scripted(new[] { "HOL_SKL_001", "HOL_SKL_003" }, 23, null, true, 3);
            lowHp.Allies[0].Command = UnitCommand.Defend;
            lowHp.Allies[0].CurrentHP = 1; // max 4 -> can heal 3 (V=3)
            lowHp.Enemies[0].CurrentHP = 2; // HOL_SKL_003 (dmg 5) can kill (K=1)
            PlayOne(lowHp, PolicyFactory.OfficialPolicyV1, "HOL");
            Assert.IsFalse(InHand(lowHp, "HOL_SKL_001"), "HP < 30%에서는 생존이 처치보다 우선해야 한다");
            Assert.IsTrue(InHand(lowHp, "HOL_SKL_003"));

            // 1b) HP == 30% (24/80 = 30.0%): NOT < 30%, so Kill beats Survival!
            var at30 = Scripted(new[] { "HOL_SKL_001", "HOL_SKL_003" }, 24, null, true, 3);
            at30.Allies[0].Command = UnitCommand.Defend;
            at30.Allies[0].CurrentHP = 1;
            at30.Enemies[0].CurrentHP = 2;
            PlayOne(at30, PolicyFactory.OfficialPolicyV1, "HOL");
            Assert.IsFalse(InHand(at30, "HOL_SKL_003"), "HP 30% 정확히는 미만 조건이 아니므로 처치가 우선해야 한다");
            Assert.IsTrue(InHand(at30, "HOL_SKL_001"));

            // 2) Kill beats Lv3 summon
            var killVsLv3 = Scripted(new[] { "HOL_SKL_003", "NEC_MON_011" }, 80, null, false, 3);
            killVsLv3.Enemies[0].CurrentHP = 2;
            PlayOne(killVsLv3, PolicyFactory.OfficialPolicyV1, "NEC");
            Assert.IsFalse(InHand(killVsLv3, "HOL_SKL_003"));
            Assert.IsTrue(InHand(killVsLv3, "NEC_MON_011"));

            // 3) Lv3 summon beats Sacrifice/Crystal (NEU_ACT_002 with 2-cost monster NEC_MON_008 -> G=2)
            var lv3VsCrystal = Scripted(new[] { "NEC_MON_011", "NEU_ACT_002", "NEC_MON_008" }, 80, null, false, 3);
            PlayOne(lv3VsCrystal, PolicyFactory.OfficialPolicyV1, "NEC");
            Assert.IsFalse(InHand(lv3VsCrystal, "NEC_MON_011"));
            Assert.IsTrue(InHand(lv3VsCrystal, "NEU_ACT_002"));

            // 4) Sacrifice/Crystal (G > 0) beats Attack
            // NEC_ACT_001 (cost 1) with FirstSacrificeBonus=1 on Lv1 ally -> gain 1+1+1 = 3, G = 2 > 0
            var sacVsAttack = Scripted(new[] { "NEC_ACT_001", "HOL_SKL_003" }, 80, "REL_BLOOD_CHALICE", true, 3);
            sacVsAttack.FirstSacrificeBonus = 1;
            PlayOne(sacVsAttack, PolicyFactory.OfficialPolicyV1, "NEC");
            Assert.IsFalse(InHand(sacVsAttack, "NEC_ACT_001"));
            Assert.IsTrue(InHand(sacVsAttack, "HOL_SKL_003"));

            // 5) Attack beats Lv1 summon fallback
            var atkVsLv1 = Scripted(new[] { "HOL_SKL_003", "NEC_MON_001" }, 80, null, false, 3);
            PlayOne(atkVsLv1, PolicyFactory.OfficialPolicyV1, "NEC");
            Assert.IsFalse(InHand(atkVsLv1, "HOL_SKL_003"));
            Assert.IsTrue(InHand(atkVsLv1, "NEC_MON_001"));
        }

        [Test]
        public void OfficialGreedy_EvaluatesSurvivalHealCapShieldCapAndRatioExact()
        {
            // Overheal excluded: ally at 3/4 HP -> HOL_SKL_001 (heal 5, cost 1) gives actual V=1,
            // while HOL_SKL_002 (shield 4, cost 1) gives V=4 -> HOL_SKL_002 wins!
            var overheal = Scripted(new[] { "HOL_SKL_001", "HOL_SKL_002" }, 20, null, true, 3);
            overheal.Allies[0].Command = UnitCommand.Defend;
            overheal.Allies[0].CurrentHP = 3; // max 4 -> missing 1
            PlayOne(overheal, PolicyFactory.OfficialPolicyV1, "HOL");
            Assert.IsFalse(InHand(overheal, "HOL_SKL_002"));
            Assert.IsTrue(InHand(overheal, "HOL_SKL_001"));

            // Shield cap 99 & no double-count on NEC_SKL_002 (allies 3 + Front 2 = 5, capped to 2 when Shield=97)
            // vs HOL_SKL_001 healing 3 -> V(HOL_SKL_001)=3 > V(NEC_SKL_002)=2 at same cost 1!
            var capped = Scripted(new[] { "NEC_SKL_002", "HOL_SKL_001" }, 20, null, true, 3);
            capped.Allies[0].Command = UnitCommand.Defend;
            capped.Allies[0].CurrentHP = 1; // missing 3
            capped.Allies[0].Shield = 97;   // room only 2 (99 - 97)
            PlayOne(capped, PolicyFactory.OfficialPolicyV1, "HOL");
            Assert.IsFalse(InHand(capped, "HOL_SKL_001"), "보호막 상한 99 반영으로 V=2인 방벽보다 실제 회복 V=3이 우선해야 한다");
            Assert.IsTrue(InHand(capped, "NEC_SKL_002"));

            // Exact V/D ratio: HOL_SKL_002 (V=4, C=1 -> 4/1=4) beats HOL_ACT_004 (V=8, C=3 -> 8/3=2.67)
            var ratio = Scripted(new[] { "HOL_ACT_004", "HOL_SKL_002" }, 20, null, true, 3);
            ratio.Allies[0].Command = UnitCommand.Defend;
            ratio.Allies[0].MaxHP.BaseValue = 20;
            ratio.Allies[0].CurrentHP = 12; // missing 8
            PlayOne(ratio, PolicyFactory.OfficialPolicyV1, "HOL");
            Assert.IsFalse(InHand(ratio, "HOL_SKL_002"));
            Assert.IsTrue(InHand(ratio, "HOL_ACT_004"));

            // Defend command (C=0, D=1, V=4) beats cost-1 HOL_SKL_002 (C=1, D=1, V=4) on lower cost C=0 < C=1!
            var defendWins = Scripted(new[] { "HOL_SKL_002" }, 20, null, true, 3);
            PlayOne(defendWins, PolicyFactory.OfficialPolicyV1, "HOL");
            Assert.AreEqual(UnitCommand.Defend, defendWins.Allies[0].Command);
            Assert.IsTrue(InHand(defendWins, "HOL_SKL_002"));
        }

        [Test]
        public void OfficialGreedy_EvaluatesKillCountCostEffectiveDamageAndShieldOverkill()
        {
            var data = StageOneBattleSim.Loaded();

            // Kill stage: K desc -> C asc -> E desc
            // Two enemies at HP 3: ELE_ACT_002 (AoE 5, cost 2 -> K=2) beats HOL_SKL_003 (single 5, cost 1 -> K=1)
            var multiKill = Scripted(new[] { "HOL_SKL_003", "ELE_ACT_002" }, 80, null, false, 3);
            multiKill.Enemies[0].CurrentHP = 3;
            Assert.IsTrue(multiKill.Field.PlaceEnemy(new RuntimeEnemy("E2", "ENE_TEST", 40, 1, 0, false) { CurrentHP = 3 }, SlotPosition.Middle, multiKill));
            PlayOne(multiKill, PolicyFactory.OfficialPolicyV1, "ELE");
            Assert.IsFalse(InHand(multiKill, "ELE_ACT_002"));
            Assert.IsTrue(InHand(multiKill, "HOL_SKL_003"));

            // Attack stage: Shield reduces E, overkill excluded, multi-hit BEA_SKL_002 caps at remaining HP!
            // Enemy1 (Front, DEF 1): Shield 10, HP 10 -> HOL_SKL_003 (raw 4) gives E=0 on Enemy1!
            // Enemy2 (Middle, DEF 0): Shield 0, HP 10 -> HOL_SKL_003 (raw 5) gives E=5 on Enemy2 -> targets Enemy2!
            var shieldCtx = Scripted(new[] { "HOL_SKL_003" }, 80, null, false, 3);
            shieldCtx.Enemies[0].Shield = 10;
            var e2 = new RuntimeEnemy("E2", "ENE_TEST", 10, 1, 0, false);
            Assert.IsTrue(shieldCtx.Field.PlaceEnemy(e2, SlotPosition.Middle, shieldCtx));
            PlayOne(shieldCtx, PolicyFactory.OfficialPolicyV1, "HOL");
            Assert.AreEqual(10, shieldCtx.Enemies[0].Shield, "보호막에 막혀 유효 피해 0인 적 대신 유효 피해가 큰 적을 골라야 한다");
            Assert.AreEqual(5, e2.CurrentHP);

            // Multi-hit overkill cap: 3 BEA allies -> BEA_SKL_002 deals 3 hits of 3 (raw 2 each vs Front DEF 1 = 6 total),
            // against enemy HP 4 -> capped to E=4 (cost 1 -> E/D=4).
            // Compare with ELE_ACT_002 (cost 2, 1 enemy HP 4 -> raw 4, E=4, E/D=2): BEA_SKL_002 wins on E/D (4 > 2) and on C (1 < 2)!
            var multiHit = Scripted(new[] { "BEA_SKL_002", "ELE_ACT_002" }, 80, null, false, 3);
            for (int i = 0; i < 3; i++)
            {
                var m = MonsterFactory.FromCard(multiHit, data.Cards.Get("BEA_MON_001"), data.Cards.Get("BEA_MON_001").CreateCard(100 + i, false));
                Assert.AreEqual(SummonResult.Placed, multiHit.Field.TrySummonAlly(m, (SlotPosition)i, multiHit));
            }
            multiHit.Queue.Process();
            multiHit.Enemies[0].CurrentHP = 5; // BEA_SKL_002 kills (K=1, C=1) vs ELE_ACT_002 (raw 4, K=0)
            PlayOne(multiHit, PolicyFactory.OfficialPolicyV1, "BEA");
            Assert.IsFalse(InHand(multiHit, "BEA_SKL_002"));
            Assert.IsTrue(InHand(multiHit, "ELE_ACT_002"));
        }

        [Test]
        public void OfficialGreedy_EvaluatesSacrificeLevelAndNetCrystalGain()
        {
            // NEU_ACT_002 (cost 2, banishing 2-cost NEC_MON_008 -> gain 4, G=2, SacLevel=0)
            // vs NEC_ACT_001 (cost 1, sacrificing Lv1 ally with FirstSacrificeBonus=1 -> gain 1+1+1=3, G=2, SacLevel=1)
            // Same G=2 -> SacLevel 0 (NEU_ACT_002) beats SacLevel 1 (NEC_ACT_001)!
            var ctx = Scripted(new[] { "NEC_ACT_001", "NEU_ACT_002", "NEC_MON_008" }, 80, "REL_BLOOD_CHALICE", true, 3);
            ctx.FirstSacrificeBonus = 1;
            PlayOne(ctx, PolicyFactory.OfficialPolicyV1, "NEC");
            Assert.IsFalse(InHand(ctx, "NEU_ACT_002"), "동일 순증가 G=2에서는 희생 레벨 0(희생 없음)이 희생 레벨 1보다 우선해야 한다");
            Assert.IsTrue(InHand(ctx, "NEC_ACT_001"));
            Assert.AreEqual(1, ctx.Allies.Count);

            // FIX-06 condition: Soulbound ally cannot be sacrificed by Sacrifice or NEC_ACT_001
            var soulbound = Scripted(new[] { "NEC_ACT_001", "HOL_SKL_003" }, 80, null, true, 3);
            soulbound.Allies[0].Tags.Add("Soulbound");
            PlayOne(soulbound, PolicyFactory.OfficialPolicyV1, "NEC");
            Assert.IsTrue(InHand(soulbound, "NEC_ACT_001"), "영혼 결속 아군은 희생할 수 없으므로 공격으로 넘어가야 한다");
            Assert.IsFalse(InHand(soulbound, "HOL_SKL_003"));

            // Ordinal tie-break: two identical HOL_SKL_003 cards (instance 1 and 2) -> lowest ordinal key ("play:1:...") wins
            var tie = Scripted(new[] { "HOL_SKL_003", "HOL_SKL_003" }, 80, null, false, 3);
            int firstId = tie.Player.Deck.Hand.Min(c => c.InstanceId);
            PlayOne(tie, PolicyFactory.OfficialPolicyV1, "HOL");
            Assert.IsFalse(tie.Player.Deck.Hand.Any(c => c.InstanceId == firstId), "완전 동점에서는 ordinal 후보 키가 앞선 카드가 선택돼야 한다");
        }

        [Test]
        public void OfficialGreedy_EvaluationLeavesStateAndRngUnchanged()
        {
            var idle = Scripted(new[] { "NEC_ACT_001", "NEC_MON_001", "ELE_ACT_002", "HOL_SKL_001" }, 20, "REL_BLOOD_CHALICE", true, 3);
            var probed = Scripted(new[] { "NEC_ACT_001", "NEC_MON_001", "ELE_ACT_002", "HOL_SKL_001" }, 20, "REL_BLOOD_CHALICE", true, 3);
            var policy = (HeuristicPolicy)PolicyFactory.Create(PolicyFactory.OfficialPolicyV1, "NEC", 2026);
            Assert.IsTrue(policy.EvaluationLeavesState(probed, out int legal));
            Assert.Greater(legal, 0);
            Assert.AreEqual(idle.Random.NextUInt(), probed.Random.NextUInt());
            Assert.AreEqual(idle.Player.CurrentCrystal, probed.Player.CurrentCrystal);
            Assert.AreEqual(idle.Player.CurrentHP, probed.Player.CurrentHP);
            Assert.AreEqual(idle.Player.FreeFusionAvailable, probed.Player.FreeFusionAvailable);
        }

        [Test]
        public void OfficialGreedy_FusionSelectsLowestFixedRecipeAndSkipsRandomFusion()
        {
            var data = StageOneBattleSim.Loaded();
            // Multiple fixed recipes: FUS_A (2, 10) beats FUS_B (2, 8) by recipe ID ordinal!
            var ctx = new BattleContext(51) { Cards = data.Cards, Fusion = new FusionCatalog() };
            var c10 = data.Cards.Get("NEC_MON_002").CreateCard(10, false);
            var c8 = data.Cards.Get("NEC_MON_001").CreateCard(8, false);
            var c2 = data.Cards.Get("NEC_MON_001").CreateCard(2, false);
            ctx.Player = new RuntimePlayer("P", 80, new RuntimeDeck(new List<RuntimeCard> { c10, c8, c2 }, ctx.Random, shuffle: false))
            {
                FreeFusionAvailable = true
            };
            // Soulbound tokens occupy all 3 slots so neither summon nor sacrifice is legal, isolating fusion!
            for (int i = 0; i < 3; i++)
            {
                var tok = MonsterFactory.Token(10, 1, 0);
                tok.Tags.Add("Soulbound");
                Assert.AreEqual(SummonResult.Placed, ctx.Field.TrySummonAlly(tok, (SlotPosition)i, ctx));
            }
            ctx.Queue.Process();
            Assert.IsTrue(ctx.Field.PlaceEnemy(new RuntimeEnemy("E1", "ENE_TEST", 40, 1, 0, false), SlotPosition.Front, ctx));
            ctx.StartPlayerTurn();
            // Random-only fusion must be skipped while other legal actions (e.g. target) continue!
            ctx.Fusion.AddPool("NEC", 1, "NEC_MON_005", 100);
            var policy = PolicyFactory.Create(PolicyFactory.OfficialPolicyV1, "NEC", 51);
            policy.BeginBattle();
            policy.PlayMainPhase(ctx, 10);
            Assert.AreEqual(0, ctx.FusionHistory.Count, "랜덤 융합만 가능하면 융합을 생략해야 한다");
            Assert.Greater(policy.Tally.Commands, 0, "랜덤 융합 생략 후에도 다른 합법 행동은 계속 평가돼야 한다");
            Assert.IsTrue(ctx.Player.FreeFusionAvailable, "성소 무료 융합 권리는 실제 성공 전까지 유지돼야 한다");

            // Now add two fixed recipes and verify FUS_A is chosen over FUS_B, consuming FreeFusionAvailable!
            ctx.Fusion.AddFixed("FUS_B", "NEC_MON_001", "NEC_MON_001", "NEC_MON_005");
            ctx.Fusion.AddFixed("FUS_A", "NEC_MON_001", "NEC_MON_002", "NEC_MON_006");
            policy.PlayMainPhase(ctx, 1);
            Assert.AreEqual(1, ctx.FusionHistory.Count);
            Assert.AreEqual("FUS_A", ctx.FusionHistory[0].RecipeId);
            Assert.AreEqual(2, ctx.FusionHistory[0].MaterialAInstance);
            Assert.AreEqual(10, ctx.FusionHistory[0].MaterialBInstance);
            Assert.IsFalse(ctx.Player.FreeFusionAvailable);
        }

        [Test]
        public void OfficialGreedy_NonCombatPoliciesMatchD92AndContinueOnlyRestWorks()
        {
            var data = StageOneBattleSim.Loaded();
            var official = PolicyFactory.Create(PolicyFactory.OfficialPolicyV1, "ELE", 2026);

            // 1) Card reward: class > rarity (L > R > U > C) > ordinal CardId; empty -> -1
            Assert.AreEqual(-1, official.ChooseRewardCard(data.Cards, "ELE", new string[0], System.Array.Empty<string>()));
            // ELE Common beats NEC Rare (class priority first)
            Assert.AreEqual(1, official.ChooseRewardCard(data.Cards, "ELE", new string[0], new[] { "NEC_MON_011", "ELE_MON_001" }));
            // Within same class, higher rarity wins (ELE_MON_011 is R/L > ELE_MON_001 C)
            Assert.AreEqual(1, official.ChooseRewardCard(data.Cards, "ELE", new string[0], new[] { "ELE_MON_001", "ELE_MON_011" }));
            // Same class & rarity -> ordinal CardId ascending
            Assert.AreEqual(1, official.ChooseRewardCard(data.Cards, "ELE", new string[0], new[] { "ELE_MON_002", "ELE_MON_001" }));

            // 2) Relic reward: unowned > owned, ordinal RelicId ascending
            Assert.AreEqual(-1, official.ChooseRewardRelic("ELE", new string[0], System.Array.Empty<string>()));
            Assert.AreEqual(2, official.ChooseRewardRelic("ELE", new[] { "REL_COM_001" }, new[] { "REL_COM_001", "REL_COM_003", "REL_COM_002" }));

            // 3) Event: avoid lethal option (EVT_DARK_WAGER opt 1 when HP <= 12 -> picks opt 2), else min enabled (opt 1)
            var eventRun = BattleRun();
            eventRun.CurrentHp = 12;
            Assert.AreEqual(2, MapActions.EventOption(official, "EVT_DARK_WAGER", eventRun, data));
            eventRun.CurrentHp = 13;
            Assert.AreEqual(1, MapActions.EventOption(official, "EVT_DARK_WAGER", eventRun, data));

            // 4) Rest: numeric InstanceId sort (2 < 8 < 10) for class upgrade, <30% heal, ContinueOnly completes node!
            var restDir1 = TempDir();
            var restDir2 = TempDir();
            var restDir3 = TempDir();
            try
            {
                // 4a) HP >= 30% -> upgrade class card with smallest numeric InstanceId (2 before 8 before 10)
                var upRun = RestRun();
                upRun.CurrentHp = 60; // 75% >= 30%
                upRun.Deck.Clear();
                upRun.Deck.Add(new RunCard { InstanceId = 10, CardId = "NEC_MON_001" });
                upRun.Deck.Add(new RunCard { InstanceId = 8, CardId = "NEC_MON_002" });
                upRun.Deck.Add(new RunCard { InstanceId = 2, CardId = "NEC_MON_003" });
                upRun.Deck.Add(new RunCard { InstanceId = 1, CardId = "NEU_MON_001" }); // non-class ignored when class exists
                var s1 = new SaveFileStore(restDir1, data);
                var afterUp = MapActions.PlayRest(s1, data, PolicyFactory.Create(PolicyFactory.OfficialPolicyV1, "NEC", 1), upRun, new RunMapSession(upRun, data), out string st1, out string r1);
                Assert.IsNull(st1, r1);
                Assert.IsTrue(afterUp.Deck.Single(c => c.InstanceId == 2).Upgraded, "클래스 카드 중 숫자 인스턴스 ID 최소(2)를 강화해야 한다");
                Assert.IsFalse(afterUp.Deck.Single(c => c.InstanceId == 10).Upgraded);
                Assert.AreEqual(9, afterUp.Node);

                // 4b) HP < 30% (20/80 = 25%) -> heal prioritized over upgrade
                var healRun = RestRun();
                healRun.CurrentHp = 20;
                var s2 = new SaveFileStore(restDir2, data);
                var afterHeal = MapActions.PlayRest(s2, data, PolicyFactory.Create(PolicyFactory.OfficialPolicyV1, "NEC", 1), healRun, new RunMapSession(healRun, data), out string st2, out string r2);
                Assert.IsNull(st2, r2);
                Assert.Greater(afterHeal.CurrentHp, 20);
                Assert.IsFalse(afterHeal.Deck.Any(c => c.Upgraded));
                Assert.AreEqual(9, afterHeal.Node);

                // 4c) ContinueOnly (full HP + all cards upgraded) -> completes node cleanly without Stopped/InvalidChoice!
                var contRun = RestRun();
                contRun.CurrentHp = contRun.MaxHp;
                foreach (var c in contRun.Deck) c.Upgraded = true;
                var s3 = new SaveFileStore(restDir3, data);
                var afterCont = MapActions.PlayRest(s3, data, PolicyFactory.Create(PolicyFactory.OfficialPolicyV1, "NEC", 1), contRun, new RunMapSession(contRun, data), out string st3, out string r3);
                Assert.IsNull(st3, r3);
                Assert.AreEqual(9, afterCont.Node);
            }
            finally
            {
                DeleteDir(restDir1);
                DeleteDir(restDir2);
                DeleteDir(restDir3);
            }

            // 5) Shop: class card > curse removal > unowned relic, and 1x free refresh when no class card displayed
            var shopDir = TempDir();
            try
            {
                var shopRun = ShopRun();
                shopRun.Gold = 500;
                shopRun.AddCard("CUR_002");
                var store = new SaveFileStore(shopDir, data);
                Assert.IsTrue(store.SaveRun(RunSave.Capture(shopRun, RunSavePhase.Map)));
                var afterShop = MapActions.PlayShop(new SimOptions(), data, store, PolicyFactory.Create(PolicyFactory.OfficialPolicyV1, "NEC", 7), shopRun, out string st, out string rsn);
                Assert.IsNull(st, rsn);
                Assert.IsNull(afterShop.Shop);
                Assert.AreEqual(7, afterShop.Node);
                Assert.IsFalse(afterShop.Deck.Any(c => c.CardId == "CUR_002"), "공식 상점 정책은 저주를 제거해야 한다");
                Assert.AreEqual(0, afterShop.Consumables.Count, "공식 상점 정책은 소모품을 구매하지 않는다");
            }
            finally { DeleteDir(shopDir); }

            // 5b) Shop free refresh: when no class card is displayed and RefreshCount == 0, executes 1 free refresh
            var refreshDir = TempDir();
            try
            {
                var rRun = ShopRun();
                rRun.StartClass = "HOL";
                rRun.Gold = 0; // cannot buy anything; only free refresh when no HOL card in initial stock
                var rStore = new SaveFileStore(refreshDir, data);
                Assert.IsTrue(rStore.SaveRun(RunSave.Capture(rRun, RunSavePhase.Map)));
                Assert.IsTrue(rStore.EnterShopAndPersist(rStore.LoadRun(), data));
                var opened = rStore.RestoreRun(rStore.LoadRun());
                // Force all 5 card slots to distinct non-HOL cards so free refresh triggers deterministically
                var nonHol = new[] { "NEC_MON_001", "NEC_MON_002", "NEC_MON_003", "NEC_MON_004", "NEC_MON_005" };
                for (int i = 0; i < 5; i++) opened.Shop.StockIds[i] = nonHol[i];
                Assert.IsTrue(rStore.SaveRun(RunSave.Capture(opened, RunSavePhase.Map)));
                MapActions.PlayOfficialShop(data, rStore);
                var afterRefresh = rStore.RestoreRun(rStore.LoadRun());
                Assert.AreEqual(1, afterRefresh.Shop.RefreshCount, "클래스 카드가 없고 무료 새로고침이 가능하면 정확히 1회 새로고침해야 한다");
            }
            finally { DeleteDir(refreshDir); }
        }

        [Test]
        public void Reproducibility_FullRunFiveFloors_IdenticalSeedMatchesTraceOutcomeAndSeparatesRuntimeMetadata()
        {
            var first = Run("NEC", "floor", PolicyFactory.OfficialPolicyV1, maxFloor: 5, seed: 2026, snapshot: "M2");
            var second = Run("NEC", "floor", PolicyFactory.OfficialPolicyV1, maxFloor: 5, seed: 2026, snapshot: "M2");

            Assert.That(first.Status, Is.EqualTo("RunVictory").Or.EqualTo("Defeat"),
                "전체 5층 런은 정상 승리 또는 정상 패배로 종료해야 한다: " + first.Summary());
            Assert.IsNull(first.ErrorCategory);
            Assert.AreEqual(first.Status, second.Status);
            Assert.AreEqual(first.Reason, second.Reason);
            Assert.AreEqual(first.Run.FloorReached, second.Run.FloorReached);
            Assert.AreEqual(first.Run.NodesCompleted, second.Run.NodesCompleted);
            Assert.AreEqual(first.Run.Hp, second.Run.Hp);
            Assert.AreEqual(first.Run.Gold, second.Run.Gold);
            Assert.AreEqual(first.Run.DeckSize, second.Run.DeckSize);
            Assert.AreEqual(first.ChoiceTrace.Count, second.ChoiceTrace.Count);
            Assert.Greater(first.ChoiceTrace.Count, 10, "전체 런 실행 기록에 노드·전투·선택 이력이 남아야 한다");
            Assert.IsTrue(first.ChoiceTrace.Any(e => e.Kind == "node_enter"));
            Assert.IsTrue(first.ChoiceTrace.Any(e => e.Kind == "turn_start"));
            Assert.IsTrue(first.ChoiceTrace.Any(e => e.Kind == "action" && e.InstanceId.HasValue));
            Assert.IsTrue(first.ChoiceTrace.Any(e => e.Kind == "battle_end"));
            Assert.IsTrue(first.ChoiceTrace.Any(e => e.Kind == "run_end"));

            string json1 = first.ToJson();
            string json2 = second.ToJson();
            Assert.AreEqual(json1, json2, "동일 조건 2회 전체 런의 재현용 JSON은 완전히 일치해야 한다");

            using var doc = System.Text.Json.JsonDocument.Parse(json1);
            var root = doc.RootElement;
            Assert.AreEqual("2026", root.GetProperty("base_seed").GetString());
            Assert.AreEqual(0, root.GetProperty("run_index").GetInt32());
            Assert.AreEqual("2026", root.GetProperty("run_seed").GetString());
            Assert.AreEqual("RUNSEED-ADD-INDEX-v1", root.GetProperty("run_seed_version").GetString());
            Assert.AreEqual("CORE_GAME-v1", root.GetProperty("game_rng_stream").GetString());
            Assert.AreEqual("BOT_POLICY-v1", root.GetProperty("policy_rng_stream").GetString());
            Assert.AreEqual(PolicyFactory.OfficialPolicyV1, root.GetProperty("policy").GetString());
            Assert.AreEqual("v1", root.GetProperty("policy_version").GetString());
            Assert.AreEqual("official", root.GetProperty("policy_role").GetString());
            Assert.AreEqual("M2", root.GetProperty("meta_snapshot").GetString());
            Assert.IsNotEmpty(root.GetProperty("meta_snapshot_hash").GetString());
            Assert.IsNotEmpty(root.GetProperty("data_snapshot_hash").GetString());
            Assert.IsNotEmpty(root.GetProperty("implementation_id").GetString());
            Assert.AreEqual(5, root.GetProperty("settings").GetProperty("maxFloor").GetInt32());
            Assert.AreEqual(30, root.GetProperty("settings").GetProperty("maxTurns").GetInt32());
            Assert.AreEqual(SimBot.DefaultActionCap, root.GetProperty("settings").GetProperty("maxActions").GetInt32());

            // 비결정적 실행 메타데이터는 별도 필드로 구분돼 있고 재현용 JSON 본문에 섞이지 않는다
            Assert.IsNotNull(first.RuntimeMetadata);
            Assert.IsNotEmpty(first.RuntimeMetadata.StartedAtUtc);
            Assert.GreaterOrEqual(first.RuntimeMetadata.DurationMs, 0);
            Assert.That(json1, Does.Not.Contain("StartedAtUtc"));
        }

        [Test]
        public void Reproducibility_TracingDoesNotAffectRngOrGameState()
        {
            var data = StageOneBattleSim.Loaded();
            BattleContext BuildCtx()
            {
                var run = ClassSelectionFlow.StartNewRun("TRACE-TEST", 2026, "NEC", RunSimulator.CreateSnapshot("M2"));
                var ctx = RunBattle.Start(run, data);
                ctx.StartPlayerTurn();
                return ctx;
            }
            var traced = BuildCtx();
            var untraced = BuildCtx();
            var p1 = (HeuristicPolicy)PolicyFactory.Create(PolicyFactory.OfficialPolicyV1, "NEC", 2026);
            var p2 = (HeuristicPolicy)PolicyFactory.Create(PolicyFactory.OfficialPolicyV1, "NEC", 2026);
            var entries = new List<TraceEntry>();
            p1.TraceSink = entries.Add;
            p1.BeginBattle();
            p2.BeginBattle();
            p1.PlayMainPhase(traced, 40);
            p2.PlayMainPhase(untraced, 40);
            Assert.Greater(entries.Count, 0);
            Assert.AreEqual(untraced.Random.NextUInt(), traced.Random.NextUInt());
            Assert.AreEqual(untraced.Player.CurrentCrystal, traced.Player.CurrentCrystal);
            Assert.AreEqual(untraced.Player.CurrentHP, traced.Player.CurrentHP);
            Assert.AreEqual(untraced.MetaCardsPlayed, traced.MetaCardsPlayed);
            Assert.AreEqual(untraced.Allies.Count, traced.Allies.Count);
        }

        [Test]
        public void Snapshot_LockedClassIsRejectedAsInvalidScenarioAndBatchIsolatesRuns()
        {
            // M0에서는 ELE가 잠겨 있으므로 invalid_scenario로 거절된다
            var locked = Run("ELE", "battle", PolicyFactory.OfficialPolicyV1, seed: 2026, snapshot: "M0");
            Assert.AreEqual("Error", locked.Status);
            Assert.AreEqual("invalid_scenario", locked.Reason);
            Assert.AreEqual("invalid_scenario", locked.ErrorCategory);
            Assert.IsTrue(locked.ChoiceTrace.Any(e => e.Kind == "error" && e.Reason == "invalid_scenario"));

            // 알 수 없는 스냅샷 옵션은 파싱 단계에서 거절된다
            string path = TempOutput();
            try
            {
                var bad = SimOptions.Parse(new[] { "--class", "NEC", "--seed", "2026", "--scope", "battle", "--snapshot", "M9", "--output", path }, out string error);
                Assert.IsNull(bad);
                Assert.That(error, Does.Contain("스냅샷"));

                // M2 배치에서 연속 2런은 서로 동일한 메타 스냅샷 해시로 독립 시작한다
                var opts = SimOptions.Parse(new[]
                {
                    "--class", "NEU", "--seed", "2026", "--count", "2", "--scope", "battle",
                    "--policy", PolicyFactory.OfficialPolicyV1, "--snapshot", "M2", "--output", path
                }, out error);
                Assert.IsNull(error, error);
                var batch = SimBatch.Execute(opts);
                Assert.AreEqual(2, batch.Runs.Count);
                Assert.AreEqual(0, batch.Runs[0].RunIndex);
                Assert.AreEqual(1, batch.Runs[1].RunIndex);
                Assert.AreEqual(2026L, batch.Runs[0].BaseSeed);
                Assert.AreEqual(2026L, batch.Runs[1].BaseSeed);
                Assert.AreEqual(2026L, batch.Runs[0].Seed);
                Assert.AreEqual(2027L, batch.Runs[1].Seed);
                Assert.AreEqual(batch.Runs[0].MetaHash, batch.Runs[1].MetaHash);
                // 2번째 런을 단독으로 실행해도 배치의 2번째 런과 완전히 동일하다 (이전 런 메타 누적 없음)
                var soloSecond = Run("NEU", "battle", PolicyFactory.OfficialPolicyV1, seed: 2027, snapshot: "M2");
                Assert.AreEqual(batch.Runs[1].Status, soloSecond.Status);
                Assert.AreEqual(batch.Runs[1].Run.Hp, soloSecond.Run.Hp);
                Assert.AreEqual(batch.Runs[1].Run.Gold, soloSecond.Run.Gold);
                Assert.AreEqual(batch.Runs[1].ChoiceTrace.Count, soloSecond.ChoiceTrace.Count);
            }
            finally { Cleanup(path); }
        }

        [Test]
        public void HpLossBoundary_StartEffectCur004LethalAndMaxHpChange_RecordedWithoutDamageMiscount()
        {
            var data = StageOneBattleSim.Loaded();
            var method = typeof(RunSimulator).GetMethod("Play", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);

            // 1) 전투 시작 효과(1턴 드로우 CUR_004)로 진입 즉시 패배: 진입 HP 2 -> 종료 HP 0, 순 HP 손실 2, HP 비용 2, 전투 피해 0!
            var lethalRun = RunFlow.NewRun("CUR004-LETHAL", 42, "NEC", 80, new[] { "CUR_004", "CUR_004", "CUR_004", "CUR_004", "CUR_004" }, System.Array.Empty<string>(), mode: RunMode.FiveFloors);
            lethalRun.CurrentHp = 2;
            var map = new RunMapSession(lethalRun, data);
            var session = map.EnterBattle(); // StartPlayerTurn draws CUR_004 -> HP <= 0 -> settles run.CurrentHp = 0!
            Assert.AreEqual(BattleOutcome.Defeat, session.Context.Outcome);
            Assert.AreEqual(0, lethalRun.CurrentHp, "전투 진입 중 즉시 패배 정산으로 run.CurrentHp는 이미 0이어야 한다");
            Assert.AreEqual(2, session.Context.MetaEntryHp, "MetaEntryHp는 전투 시작 효과 직전 진입 HP(2)를 보존해야 한다");
            var report = new SimReport { ClassId = "NEC", Scope = "floor", MaxFloor = 5 };
            object[] args = { new SimOptions { MaxTurns = 30, MaxActions = 40 }, data, null, PolicyFactory.Create(PolicyFactory.OfficialPolicyV1, "NEC", 42),
                lethalRun, map, session, NodeKind.Battle, report, null, null };
            method.Invoke(null, args);
            Assert.AreEqual("Defeat", args[9]);
            var record = report.Battles.Single();
            Assert.AreEqual(2, record.HpStart);
            Assert.AreEqual(0, record.HpEnd);
            Assert.AreEqual(2, record.NetHpLoss);
            Assert.AreEqual(2, record.HpCost);
            Assert.AreEqual(0, record.ActualHpDamage, "HP 비용(CUR_004)을 전투 피해로 잘못 집계하면 안 된다");
            Assert.AreEqual(0, record.ActualHpHeal);

            // 2) 최대 HP 변경은 전투 피해·회복으로 오집계하지 않고 MaxHpChange로 별도 기록한다
            var maxHpRun = RunFlow.NewRun("MAXHP-TEST", 43, "NEC", 80, StageOneBattleSim.NecStartDeck, System.Array.Empty<string>(), mode: RunMode.FiveFloors);
            maxHpRun.CurrentHp = 60;
            var maxMap = new RunMapSession(maxHpRun, data);
            var maxSession = maxMap.EnterBattle();
            maxSession.Context.Player.MaxHP.AdditiveModifier += 10;
            Assert.AreEqual(BattleOutcome.Victory, maxSession.Context.EvaluateOutcome(60, 0));
            var files = new RewardFiles();
            var store = new SaveFileStore("maxhp-test", files, data);
            var maxReport = new SimReport { ClassId = "NEC", Scope = "floor", MaxFloor = 5 };
            object[] maxArgs = { new SimOptions { MaxTurns = 30, MaxActions = 40 }, data, store, PolicyFactory.Create(PolicyFactory.OfficialPolicyV1, "NEC", 43),
                maxHpRun, maxMap, maxSession, NodeKind.Battle, maxReport, null, null };
            method.Invoke(null, maxArgs);
            var maxRec = maxReport.Battles.Single();
            Assert.AreEqual(60, maxRec.HpStart);
            Assert.AreEqual(60, maxRec.HpEnd);
            Assert.AreEqual(0, maxRec.NetHpLoss);
            Assert.AreEqual(0, maxRec.ActualHpDamage);
            Assert.AreEqual(0, maxRec.ActualHpHeal);
            Assert.AreEqual(10, maxRec.MaxHpChange);
        }

        [Test]
        public void HpLossBoundary_EndEffectMultiWaveDuplicateSettlementAndPostBattleRestExcluded()
        {
            var data = StageOneBattleSim.Loaded();
            var method = typeof(RunSimulator).GetMethod("Play", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);

            // 1) 다중 웨이브(Wave 1 + Wave 2) + 턴 종료 효과(Burn 틱)를 단일 전투 1건으로 집계하고, 전투 후 휴식 회복을 제외한다
            var run = RunFlow.NewRun("WAVE-TEST", 44, "NEC", 80, new[] { "NEC_MON_001", "NEC_MON_002", "NEC_MON_003", "NEC_MON_004", "NEC_MON_005" }, System.Array.Empty<string>(), mode: RunMode.FiveFloors);
            run.CurrentHp = 80;
            var map = new RunMapSession(run, data);
            var session = map.EnterBattle();
            var ctx = session.Context;
            // Wave 1 정리 + Wave 2 예약
            foreach (var e in ctx.Enemies.ToArray()) ctx.RemoveUnit(e);
            Assert.IsTrue(ctx.Field.PlaceEnemy(new RuntimeEnemy("W1", "ENE_TEST", 2, 0, 0, false), SlotPosition.Front, ctx));
            ctx.QueueWave(new RuntimeEnemy("W2", "ENE_TEST", 2, 0, 0, false));
            // Wave 1에서 플레이어 HP 5 피해 + Wave 1 적 처치 -> 턴 종료로 Wave 2 진입
            new DamageAction { Target = ctx.Player, BaseDamage = 5 }.Execute(ctx);
            new DamageAction { Target = ctx.Enemies[0], BaseDamage = 5 }.Execute(ctx);
            ctx.Queue.Process();
            Assert.AreEqual(BattleOutcome.None, ctx.EndPlayerTurn(), "Wave 2가 남았으므로 Wave 1 종료는 전투 종료가 아니다");
            Assert.AreEqual(1, ctx.Enemies.Count, "Wave 2 적이 배치돼야 한다");
            // Wave 2에서 플레이어에게 Burn 3, 적에게 Poison 5 부여 -> 턴 종료 효과로 적 사망 및 플레이어 3 피해 동시 발생
            ctx.StartPlayerTurn();
            ctx.Player.Statuses.Apply(StatusType.Burn, 3, ctx);
            ctx.Enemies[0].Statuses.Apply(StatusType.Poison, 5, ctx);
            Assert.AreEqual(BattleOutcome.Victory, ctx.EndPlayerTurn());
            // 중복 정산 호출해도 HP·통계가 변하지 않아야 한다 (FIX-11)
            RunBattle.Finish(run, ctx);
            int hpAfterFirstSettle = run.CurrentHp;
            int totalSacBefore = run.MetaProgress.TotalSacrifice;
            RunBattle.Finish(run, ctx);
            Assert.AreEqual(hpAfterFirstSettle, run.CurrentHp);
            Assert.AreEqual(totalSacBefore, run.MetaProgress.TotalSacrifice);

            var files = new RewardFiles();
            var store = new SaveFileStore("wave-test", files, data);
            var report = new SimReport { ClassId = "NEC", Scope = "floor", MaxFloor = 5 };
            object[] args = { new SimOptions { MaxTurns = 30, MaxActions = 40 }, data, store, PolicyFactory.Create(PolicyFactory.OfficialPolicyV1, "NEC", 44),
                run, map, session, NodeKind.Battle, report, null, null };
            var afterBattle = (RunState)method.Invoke(null, args);
            Assert.AreEqual(1, report.Battles.Count, "다중 웨이브는 전투 1건으로 집계돼야 한다");
            var rec = report.Battles.Single();
            Assert.AreEqual(80, rec.HpStart);
            Assert.AreEqual(72, rec.HpEnd, "Wave 1 피해 5 + Wave 2 종료 Burn 틱 3 = 종료 HP 72");
            Assert.AreEqual(8, rec.NetHpLoss);
            Assert.AreEqual(8, rec.ActualHpDamage);
            // 전투 종료 이후 휴식 회복을 적용해도 이미 기록된 전투 종료 HP와 순 HP 손실은 변하지 않는다
            afterBattle.StageIndex = 7;
            Assert.IsTrue(RestFlow.Heal(afterBattle, data));
            Assert.Greater(afterBattle.CurrentHp, 72);
            Assert.AreEqual(72, rec.HpEnd);
            Assert.AreEqual(8, rec.NetHpLoss);
        }

        [Test]
        public void OfficialM2Report_SmokeAndSyntheticFullSamples_VerifyWilsonVerdictsAndFields()
        {
            string path = TempOutput();
            string syntheticPath = TempOutput();
            try
            {
                // 1) M2 5개 클래스 소규모 스모크(count=1): 공식 정책·M2·5클래스 보고 구조 검증 + 공식 합격 미표시 확인
                var opts = SimOptions.Parse(new[]
                {
                    "--class", "ALL", "--seed", "2026", "--count", "1", "--scope", "floor", "--max-floor", "5",
                    "--policy", PolicyFactory.OfficialPolicyV1, "--snapshot", "M2", "--output", path
                }, out string error);
                Assert.IsNull(error, error);
                var batch = SimBatch.Execute(opts);
                Assert.AreEqual(5, batch.Runs.Count);
                CollectionAssert.AreEqual(new[] { "NEC", "ELE", "BEA", "HOL", "NEU" }, batch.EligibleClasses);
                Assert.IsEmpty(batch.IneligibleClasses);
                batch.Write(path);

                using (var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(path)))
                {
                    var root = doc.RootElement;
                    Assert.AreEqual(PolicyFactory.OfficialPolicyV1, root.GetProperty("policy").GetString());
                    Assert.AreEqual("official", root.GetProperty("policy_role").GetString());
                    Assert.AreEqual("M2", root.GetProperty("meta_snapshot").GetString());
                    Assert.AreEqual("RUNSEED-ADD-INDEX-v1", root.GetProperty("run_seed_version").GetString());
                    Assert.AreEqual("CORE_GAME-v1", root.GetProperty("game_rng_stream").GetString());
                    Assert.AreEqual("BOT_POLICY-v1", root.GetProperty("policy_rng_stream").GetString());
                    Assert.IsNotEmpty(root.GetProperty("data_snapshot_hash").GetString());
                    Assert.IsNotEmpty(root.GetProperty("meta_snapshot_hash").GetString());
                    var classes = root.GetProperty("classes");
                    Assert.AreEqual(5, classes.GetArrayLength());
                    foreach (var cls in classes.EnumerateArray())
                    {
                        var assess = cls.GetProperty("assessment");
                        Assert.IsTrue(assess.GetProperty("applicable").GetBoolean());
                        Assert.IsFalse(assess.GetProperty("isOfficialMeasurement").GetBoolean(), "소규모 스모크를 공식 측정으로 표시하면 안 된다");
                        Assert.IsTrue(assess.GetProperty("isSmokeOnly").GetBoolean());
                        Assert.AreEqual("NotOfficialSample", assess.GetProperty("officialVerdict").GetString());
                        Assert.AreEqual(1000, assess.GetProperty("initialSampleTarget").GetInt32());
                        Assert.AreEqual(4000, assess.GetProperty("maxSampleTarget").GetInt32());
                        Assert.IsTrue(assess.GetProperty("needsMoreSamples").GetBoolean());
                        var hpKind = cls.GetProperty("hpLossByKind");
                        Assert.IsTrue(hpKind.TryGetProperty("Battle", out _));
                        Assert.IsTrue(hpKind.TryGetProperty("Elite", out _));
                        Assert.IsTrue(hpKind.TryGetProperty("Boss", out _));
                        Assert.IsTrue(hpKind.TryGetProperty("Forced", out _));
                    }
                    var total = root.GetProperty("profileTotal");
                    Assert.AreEqual("M2", total.GetProperty("snapshot").GetString());
                    Assert.AreEqual(5, total.GetProperty("attempted").GetInt32());
                }

                // 2) 합성 1,000런 보고서로 5종 판정(Go / NoGo Low / NoGo High / Inconclusive / Invalid) 및 0유효런 null 검증
                var synth = new SimBatch
                {
                    Policy = PolicyFactory.OfficialPolicyV1,
                    Snapshot = "M2",
                    Scope = "floor",
                    MaxFloor = 5,
                    SeedStart = 2026,
                    Count = 1000,
                    EligibleClasses = RunSimulator.AllFiveClasses
                };
                void AddRuns(string cls, int wins, int losses, int errors)
                {
                    for (int i = 0; i < wins; i++) synth.Runs.Add(new SimReport { ClassId = cls, Status = "RunVictory", Policy = PolicyFactory.OfficialPolicyV1, Snapshot = "M2" });
                    for (int i = 0; i < losses; i++) synth.Runs.Add(new SimReport { ClassId = cls, Status = "Defeat", Policy = PolicyFactory.OfficialPolicyV1, Snapshot = "M2" });
                    for (int i = 0; i < errors; i++) synth.Runs.Add(new SimReport { ClassId = cls, Status = "Error", Reason = "simulation_error", Policy = PolicyFactory.OfficialPolicyV1, Snapshot = "M2" });
                }
                AddRuns("NEC", 375, 615, 10);  // 1.0% error -> Go
                AddRuns("ELE", 200, 800, 0);   // NoGo Low
                AddRuns("BEA", 600, 400, 0);   // NoGo High
                AddRuns("HOL", 300, 700, 0);   // Inconclusive, additionalSamples = 1000
                AddRuns("NEU", 0, 0, 1000);    // 0 valid runs -> Invalid, clearRate = null
                synth.Write(syntheticPath);

                using (var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(syntheticPath)))
                {
                    var mapByClass = doc.RootElement.GetProperty("classes").EnumerateArray()
                        .ToDictionary(c => c.GetProperty("classId").GetString(), c => c);
                    Assert.AreEqual("Go", mapByClass["NEC"].GetProperty("assessment").GetProperty("officialVerdict").GetString());
                    Assert.IsTrue(mapByClass["NEC"].GetProperty("assessment").GetProperty("isOfficialMeasurement").GetBoolean());
                    Assert.AreEqual(0, mapByClass["NEC"].GetProperty("assessment").GetProperty("additionalSamples").GetInt32());

                    Assert.AreEqual("NoGo Low", mapByClass["ELE"].GetProperty("assessment").GetProperty("officialVerdict").GetString());
                    Assert.AreEqual("NoGo High", mapByClass["BEA"].GetProperty("assessment").GetProperty("officialVerdict").GetString());

                    Assert.AreEqual("Inconclusive", mapByClass["HOL"].GetProperty("assessment").GetProperty("officialVerdict").GetString());
                    Assert.IsTrue(mapByClass["HOL"].GetProperty("assessment").GetProperty("needsMoreSamples").GetBoolean());
                    Assert.AreEqual(1000, mapByClass["HOL"].GetProperty("assessment").GetProperty("additionalSamples").GetInt32());

                    var neuAssess = mapByClass["NEU"].GetProperty("assessment");
                    Assert.AreEqual("Invalid", neuAssess.GetProperty("officialVerdict").GetString());
                    Assert.AreEqual(0, neuAssess.GetProperty("validRuns").GetInt32());
                    Assert.AreEqual(System.Text.Json.JsonValueKind.Null, neuAssess.GetProperty("clearRate").ValueKind);
                    Assert.AreEqual(System.Text.Json.JsonValueKind.Null, neuAssess.GetProperty("wilsonLower").ValueKind);
                    Assert.AreEqual(System.Text.Json.JsonValueKind.Null, neuAssess.GetProperty("wilsonUpper").ValueKind);
                }
            }
            finally
            {
                Cleanup(path);
                Cleanup(syntheticPath);
            }
        }

        [TestCase("NEC")]
        [TestCase("ELE")]
        [TestCase("BEA")]
        [TestCase("HOL")]
        [TestCase("NEU")]
        public void OfficialGreedy_M2AllFiveClasses_MinimalFirstBattleSmoke(string classId)
        {
            var report = Run(classId, "battle", PolicyFactory.OfficialPolicyV1, seed: 2026, snapshot: "M2");
            Assert.AreEqual(PolicyFactory.OfficialPolicyV1, report.Policy);
            Assert.AreEqual("M2", report.Snapshot);
            Assert.That(report.Status, Is.EqualTo("ScopeCompleted").Or.EqualTo("Defeat"));
            StringAssert.Contains("\"policy_role\": \"official\"", report.ToJson());
        }

        [Test]
        public void OfficialAndComparisonPolicies_AreSeparatedInReportsAndRunMinimalSmoke()
        {
            var official = Run("NEC", "battle", PolicyFactory.OfficialPolicyV1, seed: 2026, snapshot: "M2");
            var comparison = Run("NEC", "battle", "greedy", seed: 2026, snapshot: "M2");
            StringAssert.Contains("\"policy_role\": \"official\"", official.ToJson());
            StringAssert.Contains("\"policy\": \"RULE-GREEDY-v1\"", official.ToJson());
            StringAssert.Contains("\"policy_role\": \"comparison\"", comparison.ToJson());
            StringAssert.Contains("\"policy\": \"greedy\"", comparison.ToJson());
            Assert.That(official.Status, Is.EqualTo("ScopeCompleted").Or.EqualTo("Defeat"));
            Assert.AreEqual(official.ToJson(), Run("NEC", "battle", PolicyFactory.OfficialPolicyV1, seed: 2026, snapshot: "M2").ToJson());
        }

        [Test]
        public void SnapshotRun_M2NeuReplaysWithSameReport()
        {
            var first = Run("NEU", "battle", "nec-bot", snapshot: "M2");
            var second = Run("NEU", "battle", "nec-bot", snapshot: "M2");
            Assert.That(first.Status, Is.EqualTo("ScopeCompleted").Or.EqualTo("Defeat"));
            Assert.AreEqual("M2", first.Snapshot);
            Assert.IsNotEmpty(first.ContentHash);
            Assert.IsNotEmpty(first.MetaHash);
            Assert.AreEqual(first.ToJson(), second.ToJson());
        }

        static SimReport Run(string classId, string scope, string policy, int maxFloor = 1, int? maxActions = null, long seed = 2026, bool metrics = false, string snapshot = null)
        {
            string path = TempOutput();
            try
            {
                var args = new List<string>
                {
                    "--class", classId, "--seed", seed.ToString(), "--scope", scope, "--policy", policy,
                    "--max-floor", maxFloor.ToString(), "--output", path
                };
                if (snapshot != null) args.AddRange(new[] { "--snapshot", snapshot });
                if (metrics) args.Add("--metrics");
                if (maxActions.HasValue)
                {
                    args.Add("--max-actions");
                    args.Add(maxActions.Value.ToString());
                }
                var options = SimOptions.Parse(args.ToArray(), out string error);
                Assert.IsNull(error, error);
                return new RunSimulator().Run(options);
            }
            finally { Cleanup(path); }
        }

        static string TempOutput()
        {
            string dir = Path.Combine(Path.GetTempPath(), "dl-policy-" + System.Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            return Path.Combine(dir, "out.json");
        }

        static void Cleanup(string path)
        {
            string dir = Path.GetDirectoryName(path);
            if (dir != null && Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }
}
