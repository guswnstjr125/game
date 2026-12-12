using System.Collections.Generic;
using System.Linq;
using DarkLegion.Core;
using NUnit.Framework;

namespace DarkLegion.Tests.EditMode
{
    /// <summary>IMP-032A PM-CHECK-05 특수 이벤트 전투 보상 책임 단일화.</summary>
    [Category("IMP-032A")]
    public class Imp032aRewardIntegrationTests
    {
        private GameDataLoadResult _data;

        [SetUp]
        public void SetUp()
        {
            _data = GameDataLoader.Load(StageOneBattleSim.Data());
        }

        private static RunState NewRun(string runId, long seed)
        {
            var meta = MetaSaveDTO.New();
            meta.UnlockedClasses.Add("ELE");
            meta.UnlockedClasses.Add("BEA");
            meta.UnlockedClasses.Add("HOL");
            var start = ClassSelectionFlow.TryStartNewRun(runId, seed, "NEC", RunStartProfile.FromMeta(meta));
            Assert.IsTrue(start.Started);
            var run = start.Run;
            run.StageIndex = 2;
            if (run.Map.KindAt(run.Floor, run.Node) != NodeKind.Event)
            {
                for (int i = 0; i < 9; i++)
                {
                    run.StageIndex = i;
                    if (run.Map.KindAt(run.Floor, run.Node) == NodeKind.Event) break;
                }
            }
            Assert.AreEqual(NodeKind.Event, run.Map.KindAt(run.Floor, run.Node));
            return run;
        }

        private RunState OpenBattle(string runId, int seedStart)
        {
            for (int seed = seedStart; seed < seedStart + 80; seed++)
            {
                var run = NewRun(runId + "-" + seed, seed);
                run.NodeEventIds[run.CurrentNodeId] = "EVT_SOUL_PRISON";
                var entered = OfficialEventFlow.Enter(run, _data, run.RunId, run.CurrentNodeId);
                Assert.IsTrue(entered.Ok, entered.Reason);
                var selected = OfficialEventFlow.Select(run, _data, new OfficialEventRequest
                {
                    RunId = run.RunId,
                    NodeId = run.CurrentNodeId,
                    Option = 1
                });
                if (selected.NeedsSpecialBattle) return run;
                if (selected.NeedsCardChoice)
                    Assert.IsTrue(OfficialEventFlow.Select(run, _data, new OfficialEventRequest
                    {
                        RunId = run.RunId,
                        NodeId = run.CurrentNodeId,
                        Option = 1,
                        SkipCard = true
                    }).Ok);
            }
            Assert.Fail("battle branch missing");
            return null;
        }

        private BattleContext SettleVictory(RunState run)
        {
            // IMP-076: 실제 특수 전투 세션(ENC.F{층}.N3)만 승리로 인정하므로 공식 진입으로 연다
            var view = OfficialEventFlow.Inspect(run, _data, run.RunId, run.CurrentNodeId);
            var startStatus = SpecialEventBattle.TryStart(run, _data, new SpecialEventBattleRequest
            {
                RunId = run.RunId,
                NodeId = run.CurrentNodeId,
                Floor = run.Floor,
                EventId = view.EventId,
                EncounterId = view.EncounterId,
                BattleExecutionId = view.BattleExecutionId
            }, SpecialEventBattle.CoreOnlyCheckpoint, out var start);
            Assert.AreEqual(SpecialEventBattleStatus.Started, startStatus);
            var battle = start.Battle;
            int guard = 0;
            while (battle.Outcome == BattleOutcome.None && guard++ < 40)
            {
                var alive = battle.Enemies.ToArray();
                if (alive.Length == 0)
                {
                    if (!battle.HasPendingEnemies) break;
                    battle.EndRound(); // 대기 Wave 배치 (D-72)
                    continue;
                }
                foreach (var enemy in alive)
                    battle.Queue.EnqueueMain(new DamageAction { Source = battle.Player, Target = enemy, BaseDamage = enemy.CurrentHP + enemy.Shield + 999, IsStatusTick = true });
                battle.Queue.Process();
                battle.EvaluateOutcome();
            }
            Assert.AreEqual(BattleOutcome.Victory, battle.Outcome);
            RunBattle.Finish(run, battle);
            return battle;
        }

        private OfficialSpecialBattleResult VictoryOf(RunState run)
        {
            var view = OfficialEventFlow.Inspect(run, _data, run.RunId, run.CurrentNodeId);
            return new OfficialSpecialBattleResult
            {
                RunId = run.RunId,
                NodeId = run.CurrentNodeId,
                EncounterId = view.EncounterId,
                ExecutionId = view.BattleExecutionId,
                Outcome = OfficialSpecialBattleOutcome.Victory
            };
        }

        private static RewardCardCatalog Cards()
        {
            var cat = new RewardCardCatalog();
            cat.Add(new RewardCardDefinition("RD15_C_NEC_M01", "NEC", RewardCardScope.ClassObtainable));
            cat.Add(new RewardCardDefinition("RD15_C_NEC_M02", "NEC", RewardCardScope.ClassObtainable));
            cat.Add(new RewardCardDefinition("RD15_C_NEC_S01", "NEC", RewardCardScope.ClassObtainable));
            cat.Add(new RewardCardDefinition("RD15_C_NEC_S02", "NEC", RewardCardScope.ClassObtainable));
            return cat;
        }

        private static long RewardConsumed(RunState run)
        {
            var key = BattleRewards.StreamKeyFor(run.Floor, run.StageIndex, BattleRewardKind.SpecialEventBattle);
            var streams = run.EnsureRngStreams();
            return streams.HasStream(key) ? streams.ConsumedCountOf(key) : 0L;
        }

        [Test]
        public void Check05_EventVictory_GrantsOfficialRewardOnce_AndBlocksBothDirections()
        {
            var run = OpenBattle("RUN-INT-ONCE", 4100);
            string nodeId = run.CurrentNodeId;
            var victory = VictoryOf(run);
            var view = OfficialEventFlow.Inspect(run, _data, run.RunId, nodeId);
            Assert.AreEqual(3, view.CardChoices.Count);
            Assert.AreEqual(3, view.CardChoices.Distinct().Count());
            CollectionAssert.DoesNotContain(view.CardChoices, OfficialTopCardIds.Nec[0]);
            var settled = SettleVictory(run);
            int gold = run.Gold;
            int hp = run.CurrentHp;
            int deck = run.Deck.Count;
            long rewardRng = RewardConsumed(run);

            Assert.IsFalse(RunProgression.TryCompleteNode(run, run.RunId, nodeId, out _));
            Assert.IsFalse(run.HasConfirmedNodeEffect(nodeId));

            var applied = OfficialEventFlow.ApplySpecialBattleVictory(run, _data, run.RunId, nodeId, null, true, victory, settled);
            Assert.IsTrue(applied.Ok, applied.Reason);
            Assert.AreEqual(gold + 8, run.Gold);
            Assert.AreEqual(System.Math.Min(run.MaxHp, hp + 3), run.CurrentHp);
            Assert.AreEqual(deck, run.Deck.Count);
            Assert.AreEqual(rewardRng, RewardConsumed(run));
            Assert.IsTrue(run.TryGetFixedBattleReward(nodeId, out var offer));
            Assert.IsTrue(offer.Confirmed);
            Assert.IsTrue(offer.IsSpecialEventReward);
            Assert.AreEqual(8, offer.Gold);
            Assert.AreEqual(3, offer.VictoryHealRequested);
            Assert.AreEqual(3, offer.CardChoices.Count);
            Assert.AreEqual(offer.CardChoices.Count, offer.CardChoices.Distinct().Count());
            Assert.IsFalse(offer.CardChoices.Any(OfficialTopCardIds.IsAnyOfficialTop));
            Assert.IsTrue(run.HasConfirmedBattleRewardKey(offer.RewardKey));
            Assert.IsTrue(run.HasConfirmedBattleExecution(victory.ExecutionId));
            Assert.IsFalse(OfficialEventFlow.HasPendingSpecialBattle(run, nodeId));
            Assert.IsTrue(run.HasConfirmedNodeEffect(nodeId));
            Assert.AreEqual(nodeId, run.CurrentNodeId);

            Assert.IsFalse(BattleRewards.TryConfirm(run, run.RunId, offer, null, null, out var again));
            Assert.AreEqual(BattleRewardStatus.RewardAlreadyConfirmed, again);
            Assert.AreEqual(gold + 8, run.Gold);
            Assert.AreEqual(deck, run.Deck.Count);

            Assert.IsFalse(OfficialEventFlow.ApplySpecialBattleVictory(run, _data, run.RunId, nodeId, null, true, victory, settled).Ok);
            Assert.AreEqual(gold + 8, run.Gold);
            Assert.AreEqual(deck, run.Deck.Count);
            Assert.AreEqual(1, run.ConfirmedBattleRewardKeys.Count);

            Assert.IsTrue(RunProgression.TryCompleteNode(run, run.RunId, nodeId, out var done));
            Assert.AreEqual(NodeCompleteStatus.Ok, done.Status);
            Assert.AreNotEqual(nodeId, run.CurrentNodeId);
        }

        [Test]
        public void Check05_BattleRewardsConfirmFirst_BlocksEventPathWithoutSecondGrant()
        {
            var run = OpenBattle("RUN-INT-FIRST", 4300);
            string nodeId = run.CurrentNodeId;
            var victory = VictoryOf(run);
            var settled = SettleVictory(run);
            var waiting = OfficialEventFlow.ApplySpecialBattleVictory(run, _data, run.RunId, nodeId, 0, false, victory, settled);
            Assert.IsTrue(waiting.Ok, waiting.Reason);

            var second = OpenBattle("RUN-INT-PRE", 4500);
            string secondNode = second.CurrentNodeId;
            var secondVictory = VictoryOf(second);
            var secondSettled = SettleVictory(second);
            var inspectCards = OfficialEventFlow.Inspect(second, _data, second.RunId, secondNode).CardChoices;
            Assert.AreEqual(3, inspectCards.Count);
            long rewardBefore = RewardConsumed(second);

            Assert.IsTrue(BattleRewards.TryRegisterFixedSpecialEventReward(
                second, second.RunId, secondNode, "EVT_SOUL_PRISON", secondVictory.ExecutionId, BattleOutcome.Victory,
                inspectCards, out var offer, out var reg, 8, 3));
            Assert.AreEqual(BattleRewardStatus.Ok, reg);
            Assert.AreEqual(rewardBefore, RewardConsumed(second));
            CollectionAssert.AreEqual(inspectCards, offer.CardChoices);

            Assert.IsFalse(BattleRewards.TryGenerateOrGet(
                second, second.RunId, secondNode, BattleRewardKind.Normal, BattleOutcome.Victory, Cards(), null, out _, out var dup));
            Assert.AreEqual(BattleRewardStatus.RewardKeyMismatch, dup);

            int gold = second.Gold;
            int deck = second.Deck.Count;
            Assert.IsTrue(BattleRewards.TryConfirm(second, second.RunId, offer, 0, null, out var conf));
            Assert.AreEqual(BattleRewardStatus.Ok, conf);
            Assert.AreEqual(gold + 8, second.Gold);
            Assert.AreEqual(deck + 1, second.Deck.Count);
            Assert.AreEqual(inspectCards[0], offer.ClaimedCardId);
            int goldAfter = second.Gold;
            int deckAfter = second.Deck.Count;
            int hpAfter = second.CurrentHp;

            Assert.IsFalse(OfficialEventFlow.ApplySpecialBattleVictory(second, _data, second.RunId, secondNode, 0, false, secondVictory, secondSettled).Ok);
            Assert.AreEqual(goldAfter, second.Gold);
            Assert.AreEqual(deckAfter, second.Deck.Count);
            Assert.AreEqual(hpAfter, second.CurrentHp);
            Assert.IsTrue(second.HasConfirmedNodeEffect(secondNode));
            Assert.IsFalse(OfficialEventFlow.HasPendingSpecialBattle(second, secondNode));
        }

        [Test]
        public void Check05_InvalidSettledOutcomes_LeaveRewardStateUnchanged()
        {
            var run = OpenBattle("RUN-INT-BAD", 4700);
            string nodeId = run.CurrentNodeId;
            var victory = VictoryOf(run);
            int gold = run.Gold;
            int deck = run.Deck.Count;
            long rng = RewardConsumed(run);

            var unfinished = RunBattle.StartForced(run, _data);
            Assert.IsFalse(OfficialEventFlow.ApplySpecialBattleVictory(run, _data, run.RunId, nodeId, null, true, victory, unfinished).Ok);

            var defeatedRun = OpenBattle("RUN-INT-LOSS", 5100);
            string lostNode = defeatedRun.CurrentNodeId;
            var lostVictory = VictoryOf(defeatedRun);
            int lostGold = defeatedRun.Gold;
            int lostDeck = defeatedRun.Deck.Count;
            var lostBattle = RunBattle.StartForced(defeatedRun, _data);
            lostBattle.Queue.EnqueueMain(new DamageAction { Source = lostBattle.Player, Target = lostBattle.Player, BaseDamage = lostBattle.Player.CurrentHP + lostBattle.Player.Shield + 999, IsStatusTick = true });
            lostBattle.Queue.Process();
            lostBattle.EvaluateOutcome();
            if (lostBattle.Outcome == BattleOutcome.None)
            {
                lostBattle.Player.CurrentHP = 0;
                lostBattle.EvaluateOutcome();
            }
            if (lostBattle.Outcome == BattleOutcome.Defeat)
                RunBattle.Finish(defeatedRun, lostBattle);
            Assert.IsFalse(OfficialEventFlow.ApplySpecialBattleVictory(defeatedRun, _data, defeatedRun.RunId, lostNode, null, true, lostVictory, lostBattle).Ok);
            Assert.AreEqual(lostGold, defeatedRun.Gold);
            Assert.AreEqual(lostDeck, defeatedRun.Deck.Count);
            Assert.IsFalse(defeatedRun.HasConfirmedNodeEffect(lostNode));

            var abandonRun = OpenBattle("RUN-INT-AB", 5300);
            string abandonNode = abandonRun.CurrentNodeId;
            var abandonVictory = VictoryOf(abandonRun);
            int abandonGold = abandonRun.Gold;
            var abandonBattle = RunBattle.StartForced(abandonRun, _data);
            abandonBattle.State = BattleState.PlayerPhase;
            Assert.AreEqual(BattleAbandonStatus.Accepted, RunBattle.Forfeit(abandonRun, abandonBattle));
            Assert.IsFalse(OfficialEventFlow.ApplySpecialBattleVictory(abandonRun, _data, abandonRun.RunId, abandonNode, null, true, abandonVictory, abandonBattle).Ok);
            Assert.AreEqual(abandonGold, abandonRun.Gold);
            Assert.IsFalse(abandonRun.HasConfirmedNodeEffect(abandonNode));
            Assert.AreEqual(gold, run.Gold);
            Assert.AreEqual(deck, run.Deck.Count);
            Assert.AreEqual(rng, RewardConsumed(run));
            Assert.IsTrue(OfficialEventFlow.HasPendingSpecialBattle(run, nodeId));
            Assert.IsFalse(run.HasConfirmedNodeEffect(nodeId));
            Assert.AreEqual(0, run.ConfirmedBattleRewardKeys.Count);

            var wrongEncounter = VictoryOf(run);
            wrongEncounter.EncounterId = "ENC.F1.N1";
            Assert.IsFalse(OfficialEventFlow.ApplySpecialBattleVictory(run, _data, run.RunId, nodeId, null, true, wrongEncounter, unfinished).Ok);
            Assert.AreEqual(gold, run.Gold);
            Assert.IsTrue(run.HasPendingForcedBattle(nodeId));

            var other = OpenBattle("RUN-INT-OTHER", 4900);
            var otherSettled = SettleVictory(other);
            Assert.IsFalse(OfficialEventFlow.ApplySpecialBattleVictory(run, _data, run.RunId, nodeId, null, true, victory, otherSettled).Ok);
            Assert.AreEqual(gold, run.Gold);
            Assert.AreEqual(deck, run.Deck.Count);
            Assert.IsTrue(OfficialEventFlow.HasPendingSpecialBattle(run, nodeId));
        }
    }
}
