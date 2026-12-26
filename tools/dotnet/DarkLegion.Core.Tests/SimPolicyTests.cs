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
        // SAFE-010-08: T5-21 위치 DEF 0 (IMP-010). IMP-011: 소환 턴 기본 공격 불가. IMP-013: F18 직접 공격 상호 피해(반격) 반영.
        // IMP-016B / RD06-M01: 1라운드 예고(아군 없음)가 플레이어를 가리켜 두 적 BASIC 5+5=10 피해만 늘었다 (라운드 수·보상 불변, 이벤트 추적으로 확인). 80 → 70.
        [TestCase("NEC", 4, 70, "NEU_MON_002")]
        // IMP-016B / RD06-M01: 같은 시드·봇으로 기준 develop과 비교하면 첫 분기는 1라운드 적 2기의 대상(아군 반격 → 플레이어 직접 5+5)뿐이고, 이후 반격 피해 감소와 아군 상태 차이가 이어진다. 74 → 62.
        // IMP-024A / RD08-S01·D06: 기준 develop(653c9b48)과 같은 시드·봇 비교 시 유일한 차이는 직접 희생 1회(희생 Crystal 포함)가
        // 없어진 것이다 (sacrificeCount 1 → 0, 사용 카드 9장 동일). 전투가 1라운드 늘어 4턴·62 → 5턴·57.
        [TestCase("ELE", 5, 57, "NEU_ACT_002")]
        // IMP-016B / RD06-M01: 위와 같은 사유로 10 피해만 늘었다 (라운드 수·보상 불변). 80 → 70.
        [TestCase("BEA", 5, 70, "NEU_ACT_002")]
        // IMP-016B / RD06-M01: 위와 같은 분기로 1라운드 반격(적 HP -4)이 사라져 전투가 1라운드 늘고 피해가 늘었다. 5턴·85 → 6턴·75.
        // IMP-019 / RD-15 U15-1·2: 시작 HP 80, 동일 피해 10이므로 종료 HP 70.
        [TestCase("HOL", 6, 70, "NEC_ACT_002")]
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
        [TestCase("HOL", "REL_FORBIDDEN_CANDLE", 80)]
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
            Assert.AreEqual(BattleState.PlayerPhase, withCharge.State);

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

        [TestCase("common-v1", "ELE")]
        [TestCase("greedy", "ELE")]
        [TestCase("ele-guard-v1", "ELE")]
        public void Policies_KeepCardPriorityAboveAttack_AndUseOfficialTryAttack(string policyName, string classId)
        {
            // PM-F01: LG-02 정정 검증 — 처치 가능한 아군 공격이 있어도 기존 우선순위대로 카드 행동(피해/방어)을 먼저 고르고,
            // 이후 공식 TryAttack으로 공격 가능 횟수(RemainingAttacks) 범위 안에서만 공격한다.
            var loaded = StageOneBattleSim.Loaded();
            var ctx = new BattleContext(17)
            {
                Cards = loaded.Cards,
                Fusion = loaded.Fusion,
                EnemyKits = loaded.EnemyKits
            };
            var card = loaded.Cards.Get("ELE_SKL_002").CreateCard(1, false);
            ctx.Player = new RuntimePlayer("P", 80, new RuntimeDeck(new List<RuntimeCard> { card }, ctx.Random, shuffle: false))
            {
                CurrentHP = 50
            };
            var ally = MonsterFactory.Token(10, 40, 0);
            Assert.AreEqual(SummonResult.Placed, ctx.Field.TrySummonAlly(ally, SlotPosition.Front, ctx));
            ctx.Queue.Process();
            ctx.EnemyKits.Add("ENE_PMF01_ATK", new EnemyActionDef { ActionId = "T_ATK", ActionType = "Attack", Value = 8 });
            var enemy = new RuntimeEnemy("E1", "ENE_PMF01_ATK", 5, 1, 0, false);
            Assert.IsTrue(ctx.Field.PlaceEnemy(enemy, SlotPosition.Front, ctx));
            ctx.StartPlayerTurn();
            ctx.Player.CurrentCrystal = 3;

            var policy = PolicyFactory.Create(policyName, classId, 17);
            policy.BeginBattle();
            policy.PlayMainPhase(ctx, 1);
            Assert.AreEqual(0, policy.RejectedPlays, policy.BlockReason);
            Assert.IsFalse(InHand(ctx, "ELE_SKL_002"), policyName + " should play card before attack");
            Assert.AreEqual(1, ally.RemainingAttacks, policyName + " should not consume attack before card");
            Assert.IsFalse(enemy.IsDead);

            policy.PlayMainPhase(ctx, 4);
            Assert.AreEqual(0, policy.RejectedPlays, policy.BlockReason);
            Assert.IsNull(policy.BlockReason);
            Assert.AreEqual(0, ally.RemainingAttacks, policyName + " should execute official TryAttack");
            Assert.IsTrue(enemy.IsDead);
            Assert.AreEqual(BattleOutcome.Victory, ctx.Outcome);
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
                Assert.That(ctx.State, Is.EqualTo(BattleState.PlayerPhase).Or.EqualTo(BattleState.End));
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
            // 카드 피해 5, 앞줄 DEF 0 → 5 (T5-21). 화상 추가 없음.
            Assert.AreEqual(35, ctx.Enemies[0].CurrentHP);
            Assert.AreEqual(5, ctx.MetaCardDamage["ELE_ACT_002"]);
            Assert.AreEqual(0, ctx.MetaUnattributedDamage);

            var ally = new RuntimeMonster("A", "ALLY", 20, 6, 0, null);
            new DamageAction { Source = ally, Target = ctx.Enemies[0], BaseDamage = 6, IsAttack = true }.Execute(ctx);
            // 소환수 공격 6, DEF 0 → 6. 카드에 넣지 않는다.
            Assert.AreEqual(29, ctx.Enemies[0].CurrentHP);
            Assert.AreEqual(6, ctx.MetaUnattributedDamage);
            Assert.AreEqual(5, ctx.MetaCardDamage["ELE_ACT_002"]);

            new DamageAction { Target = ctx.Enemies[0], BaseDamage = 3, IsStatusTick = true, DotType = StatusType.Burn }.Execute(ctx);
            Assert.AreEqual(26, ctx.Enemies[0].CurrentHP);
            Assert.AreEqual(3, ctx.MetaBurnDamage);
            Assert.AreEqual(5, ctx.MetaCardDamage["ELE_ACT_002"]);
            Assert.AreEqual(6, ctx.MetaUnattributedDamage);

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
            // IMP-024B: 부활 대상은 사망 개체가 아니라 사망 표식 카드다 (RD08-V02). 사망 개체를 대상으로 주면 거부한다.
            Assert.AreEqual(PlayResult.InvalidTarget, ctx.PlayCard(prayer, ally));
            Assert.AreEqual(PlayResult.Ok, ctx.PlayCard(new CardPlay { Card = prayer, ReviveTargets = new[] { monsterCard } }));
            ctx.Queue.Process();
            // IMP-024B: 부활 HP = 최대 HP (RD08-Z04, RD-08 §15 #13 REPLACE: 기존 50% → 10). 사망 개체를 되살리지 않고 새 개체 (Z03).
            Assert.AreEqual(1, ctx.MetaRevives);
            Assert.IsTrue(ally.IsDead);
            var revived = ctx.Allies.Single(a => !a.IsDead);
            Assert.AreSame(monsterCard, revived.SourceCard);
            Assert.AreEqual(10, revived.CurrentHP);
            Assert.IsFalse(ctx.TryReviveAlly(ally, 5));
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
            var intent = attackIntent
                ? new EnemyActionDef { ActionId = "T_ATK", ActionType = "Attack", Value = 8 }
                : new EnemyActionDef { ActionId = "T_GUARD", ActionType = "GainShield", Value = 4 };
            string kitId = attackIntent ? "ENE_TEST_ATK" : "ENE_TEST_GUARD";
            ctx.EnemyKits.Add(kitId, intent); // 예고는 실제 행동표에서 확정한다 (외부 주입 경로 없음)
            Assert.IsTrue(ctx.Field.PlaceEnemy(new RuntimeEnemy("E1", kitId, 40, 6, 0, false), SlotPosition.Front, ctx));
            ctx.StartPlayerTurn();
            ctx.Player.CurrentHP = 70;
            ctx.Player.CurrentCrystal = 3;
            return ctx;
        }

        // IMP-016B 검증 목적 분리: 패배 상태의 저장·복원 계약(HPDepleted, HP 0, SaveFailed 아님)만 확인한다. 패배 노드 위치는 콘텐츠·봇 의존이라 원본 테스트에 둔다.
        [Test]
        public void SaveFailed_Seed2389_DefeatContract_IndependentOfDefeatNode()
        {
            var report = Run("HOL", "floor", "random", maxFloor: 5, seed: 2389);
            Assert.AreEqual("Defeat", report.Status, report.Summary());
            Assert.AreEqual("HPDepleted", report.Reason);
            Assert.AreEqual(0, report.Run.Hp);
            Assert.AreNotEqual("SaveFailed", report.Status);
            Assert.IsFalse(string.IsNullOrEmpty(report.Run.NextNode));
        }

        [Test]
        [Category("LegacyBotRegression")] // IMP-016B 한시 분리: IMP-062(#254)·IMP-064(#256)에서 재검증. 필수 검증에서만 제외, 코드·검증 조건 보존.
        public void SaveFailed_Seed2389_IsLethalEventNotASaveBug()
        {
            var report = Run("HOL", "floor", "random", maxFloor: 5, seed: 2389);
            Assert.AreEqual("Defeat", report.Status, report.Summary());
            Assert.AreEqual("HPDepleted", report.Reason);
            Assert.AreEqual(0, report.Run.Hp);
            // IMP-010: 위치 DEF 제거·독립 보스. IMP-011: 소환 턴 공격 불가. IMP-013: F18 반격 적용으로 경과가 바뀌어 F2-N5에서 HPDepleted.
            // SaveFailed는 발생하지 않는다 (기존 안전 계약 유지).
            Assert.AreEqual("F2-N5", report.Run.NextNode);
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
        [Category("LegacyBotRegression")] // IMP-016B 한시 분리: IMP-062(#254)·IMP-064(#256)에서 재검증. 필수 검증에서만 제외, 코드·검증 조건 보존.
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
                var necStore = new SaveFileStore(necDir);
                var commonStore = new SaveFileStore(commonDir);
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
                var shop = new SaveFileStore(shopDir);
                Assert.IsTrue(shop.SaveRun(RunSave.Capture(broke, RunSavePhase.Map)));
                var left = MapActions.PlayShop(new SimOptions(), data, shop, PolicyFactory.Create("common-v1", "NEC", 7), broke, out string status, out string reason);
                Assert.IsNull(status, reason);
                Assert.AreEqual(0, left.Gold);
                Assert.AreEqual(broke.Deck.Count, left.Deck.Count);
                Assert.IsNull(left.Shop);

                var hurt = BattleRun();
                hurt.CurrentHp = 40;
                hurt.Consumables.Add("CON_HP_SMALL");
                var heal = new SaveFileStore(healDir);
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
                var purify = new SaveFileStore(purifyDir);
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
                var necStore = new SaveFileStore(necDir);
                var commonStore = new SaveFileStore(commonDir);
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
                var restStore = new SaveFileStore(restDir);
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

        static SimReport Run(string classId, string scope, string policy, int maxFloor = 1, int? maxActions = null, long seed = 2026, bool metrics = false)
        {
            string path = TempOutput();
            try
            {
                var args = new List<string>
                {
                    "--class", classId, "--seed", seed.ToString(), "--scope", scope, "--policy", policy,
                    "--max-floor", maxFloor.ToString(), "--output", path
                };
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

        /// <summary>G-1 (#246): 회사명을 바꾼 뒤에도 이전 저장 폴더와 새 저장 폴더를 모두 쓰기 금지로 지킨다.</summary>
        [TestCase("DefaultCompany")]
        [TestCase("darklegion")]
        public void UserSaveFoldersOfBothCompanyNames_AreProtected(string company)
        {
            string root = System.IO.Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.UserProfile),
                "AppData", "LocalLow", company, "DarkLegion");
            Assert.IsTrue(SimOptions.IsProtected(root));
            Assert.IsTrue(SimOptions.IsProtected(System.IO.Path.Combine(root, "SaveData", "official_run_v4.json")));
            Assert.IsFalse(SimOptions.IsProtected(root + "-other"));
        }

        /// <summary>연결 폴더(junction·심볼릭 링크)를 거쳐도 실제 위치가 사용자 저장이면 막는다 (CX-F004). 링크만 만들고 저장 폴더에는 쓰지 않는다.</summary>
        [Test]
        public void OutputThroughALinkIntoTheSaveFolder_IsProtected()
        {
            string localLow = Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.UserProfile), "AppData", "LocalLow");
            string output = TempOutput(), dir = Path.GetDirectoryName(output), first = Path.Combine(dir, "first"), second = Path.Combine(dir, "second"), safe = Path.Combine(dir, "safe");
            try
            {
                Link(first, localLow);
                Link(second, first);
                Directory.CreateDirectory(Path.Combine(dir, "real"));
                Link(safe, Path.Combine(dir, "real"));

                Assert.IsTrue(SimOptions.IsProtected(Path.Combine(first, "DarkLegion", "DarkLegion", "x.json")));
                Assert.IsTrue(SimOptions.IsProtected(Path.Combine(second, "DefaultCompany", "DarkLegion", "x.json")), "링크를 거친 링크");
                Assert.IsFalse(SimOptions.IsProtected(Path.Combine(first, "Other", "x.json")));
                Assert.IsFalse(SimOptions.IsProtected(Path.Combine(safe, "x.json")), "저장 밖을 가리키는 링크는 막지 않는다");
                Assert.IsNotNull(SimOptions.CheckOutput(Path.Combine(safe, "x.json"), out _));
            }
            finally
            {
                foreach (string link in new[] { second, first, safe }) if (new DirectoryInfo(link).LinkTarget != null) Unlink(link);
                Cleanup(output);
            }
        }

        /// <summary>링크만 지우고 가리키는 폴더는 건드리지 않는다. Linux에서는 가리키는 곳이 없는 링크도 지운다.</summary>
        static void Unlink(string link) { if (System.OperatingSystem.IsWindows()) Directory.Delete(link); else File.Delete(link); }

        static void Link(string path, string target)
        {
            if (!System.OperatingSystem.IsWindows()) { Directory.CreateSymbolicLink(path, target); return; }
            // 심볼릭 링크는 관리자 권한이 필요해 junction을 쓴다
            using (var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", "/c mklink /J \"" + path + "\" \"" + target + "\"") { CreateNoWindow = true, RedirectStandardOutput = true }))
                p.WaitForExit();
            Assert.IsNotNull(new DirectoryInfo(path).LinkTarget, "링크를 만들지 못했다");
        }
    }
}
