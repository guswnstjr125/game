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
