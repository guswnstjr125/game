using System;
using System.Linq;
using DarkLegion.Core;
using NUnit.Framework;

namespace DarkLegion.Tests.EditMode
{
    /// <summary>IMP-032A PM-CHECK-01~04, 06~07 재현. 기존 24개 계약 테스트는 유지한다.</summary>
    [Category("IMP-032A")]
    public class Imp032aPmCheckTests
    {
        private GameDataLoadResult _data;

        [SetUp]
        public void SetUp()
        {
            _data = GameDataLoader.Load(StageOneBattleSim.Data());
        }

        private static RunState NewRun(string runId, long seed = 32032L, int floor = 1)
        {
            var meta = MetaSaveDTO.New();
            meta.UnlockedClasses.Add("ELE");
            meta.UnlockedClasses.Add("BEA");
            meta.UnlockedClasses.Add("HOL");
            var start = ClassSelectionFlow.TryStartNewRun(runId, seed, "NEC", RunStartProfile.FromMeta(meta));
            Assert.IsTrue(start.Started);
            var run = start.Run;
            run.Floor = floor;
            StandOnEvent(run);
            return run;
        }

        private static void StandOnEvent(RunState run)
        {
            run.StageIndex = 2;
            if (run.Map.KindAt(run.Floor, run.Node) == NodeKind.Event) return;
            for (int i = 0; i < 9; i++)
            {
                run.StageIndex = i;
                if (run.Map.KindAt(run.Floor, run.Node) == NodeKind.Event) return;
            }
            Assert.Fail("event node missing");
        }

        private RunState Open(string eventId, string runId, long seed = 32032L, int floor = 1)
        {
            var run = NewRun(runId, seed, floor);
            run.NodeEventIds[run.CurrentNodeId] = eventId;
            var entered = OfficialEventFlow.Enter(run, _data, run.RunId, run.CurrentNodeId);
            Assert.IsTrue(entered.Ok, entered.Reason);
            return run;
        }

        private OfficialEventResult Select(RunState run, int option, int? card = null, bool skip = false, int? remove = null)
        {
            return OfficialEventFlow.Select(run, _data, new OfficialEventRequest
            {
                RunId = run.RunId,
                NodeId = run.CurrentNodeId,
                Option = option,
                CardIndex = card,
                SkipCard = skip,
                RemoveInstanceId = remove
            });
        }

        private long Consumed(RunState run, int salt) =>
            run.EnsureRngStreams().ConsumedCountOf(RngStreamKey.ForEvent(run.Floor, run.StageIndex, salt));

        private void AssertUnchanged(RunState run, int hp, int max, int gold, int deck, int relics, int buffs, long rng7, bool confirmed)
        {
            Assert.AreEqual(hp, run.CurrentHp);
            Assert.AreEqual(max, run.MaxHp);
            Assert.AreEqual(gold, run.Gold);
            Assert.AreEqual(deck, run.Deck.Count);
            Assert.AreEqual(relics, run.Relics.Count);
            Assert.AreEqual(buffs, run.NodeBuffs.Count);
            Assert.AreEqual(rng7, Consumed(run, 7));
            Assert.AreEqual(confirmed, run.HasConfirmedNodeEffect(run.CurrentNodeId));
        }

        [Test]
        public void PmCheck01_ConfirmedEffect_BlocksNewSessionAndReentry()
        {
            var legacy = NewRun("RUN-PM01-LEGACY");
            bool placed = false;
            for (int i = 0; i < 9; i++)
            {
                legacy.StageIndex = i;
                if (legacy.Map.KindAt(legacy.Floor, legacy.Node) == NodeKind.Event && RunMap.KindOf(legacy) == NodeKind.Event)
                {
                    placed = true;
                    break;
                }
            }
            Assert.IsTrue(placed, "legacy event node");
            legacy.NodeEventIds[legacy.CurrentNodeId] = "EVT_FORGOTTEN_SHRINE";
            string id = EventFlow.Enter(legacy, _data);
            Assert.IsTrue(EventFlow.Confirm(legacy, _data, EventFlow.Choose(legacy, _data, id, 3), new EventChoice()));
            Assert.IsTrue(legacy.HasConfirmedNodeEffect(legacy.CurrentNodeId));
            int hp = legacy.CurrentHp;
            int gold = legacy.Gold;
            int deck = legacy.Deck.Count;
            long rng = Consumed(legacy, 0);
            var blocked = OfficialEventFlow.Enter(legacy, _data, legacy.RunId, legacy.CurrentNodeId);
            Assert.IsFalse(blocked.Ok);
            Assert.AreEqual(hp, legacy.CurrentHp);
            Assert.AreEqual(gold, legacy.Gold);
            Assert.AreEqual(deck, legacy.Deck.Count);
            Assert.AreEqual(rng, Consumed(legacy, 0));

            var reward = NewRun("RUN-PM01-REWARD");
            Assert.IsTrue(RunProgression.TryConfirmNodeEffect(reward, reward.RunId, reward.CurrentNodeId, "Reward:node", out _, out _));
            int rewardHp = reward.CurrentHp;
            int rewardGold = reward.Gold;
            var rewardBlocked = OfficialEventFlow.Enter(reward, _data, reward.RunId, reward.CurrentNodeId);
            Assert.IsFalse(rewardBlocked.Ok);
            Assert.AreEqual(rewardHp, reward.CurrentHp);
            Assert.AreEqual(rewardGold, reward.Gold);
            Assert.IsTrue(reward.HasConfirmedNodeEffect(reward.CurrentNodeId));

            var done = Open("EVT_CURSED_CHEST", "RUN-PM01-DONE");
            Assert.IsTrue(Select(done, 2).Ok);
            int doneGold = done.Gold;
            Assert.IsFalse(OfficialEventFlow.Enter(done, _data, done.RunId, done.CurrentNodeId).Ok);
            Assert.AreEqual(doneGold, done.Gold);
            Assert.IsTrue(RunProgression.TryCompleteNode(done, done.RunId, done.CurrentNodeId, out _));
            Assert.IsFalse(OfficialEventFlow.Enter(done, _data, done.RunId, done.CurrentNodeId).Ok);
            Assert.AreEqual(doneGold, done.Gold);

            var dead = Open("EVT_CURSED_CHEST", "RUN-PM01-DEAD");
            int deadGold = dead.Gold;
            dead.CurrentHp = 0;
            dead.Outcome = RunOutcome.Defeat;
            Assert.IsFalse(Select(dead, 2).Ok);
            Assert.AreEqual(deadGold, dead.Gold);

            var stale = Open("EVT_CURSED_CHEST", "RUN-PM01-STALE");
            int staleGold = stale.Gold;
            Assert.IsFalse(OfficialEventFlow.Select(stale, _data, new OfficialEventRequest { RunId = "OTHER", NodeId = stale.CurrentNodeId, Option = 2 }).Ok);
            Assert.IsFalse(OfficialEventFlow.Select(stale, _data, new OfficialEventRequest { RunId = stale.RunId, NodeId = "F1-N9", Option = 2 }).Ok);
            Assert.AreEqual(staleGold, stale.Gold);
            Assert.IsFalse(stale.HasConfirmedNodeEffect(stale.CurrentNodeId));
        }

        [Test]
        public void PmCheck02_LethalConfirm_RejectsStaleTargetWithoutException()
        {
            var run = Open("EVT_FORGOTTEN_SHRINE", "RUN-PM02");
            while (run.Deck.Count > 1) run.RemoveCard(run.Deck[run.Deck.Count - 1]);
            run.Gold = 4;
            int target = run.Deck[0].InstanceId;
            string cardId = run.Deck[0].CardId;
            var pending = Select(run, 2, remove: target);
            Assert.IsTrue(pending.NeedsLethalConfirm);

            run.RemoveCard(run.Deck[0]);
            run.AddCard(cardId);
            Assert.AreEqual(1, run.Deck.Count);
            int hp = run.CurrentHp;
            int gold = run.Gold;
            long rng = Consumed(run, 7);
            OfficialEventResult stale = null;
            Assert.DoesNotThrow(() => stale = OfficialEventFlow.ConfirmLethal(run, _data, run.RunId, run.CurrentNodeId, pending.Generation));
            Assert.IsFalse(stale.Ok);
            Assert.AreEqual(hp, run.CurrentHp);
            Assert.AreEqual(gold, run.Gold);
            Assert.AreEqual(1, run.Deck.Count);
            Assert.AreEqual(rng, Consumed(run, 7));
            Assert.IsFalse(run.HasConfirmedNodeEffect(run.CurrentNodeId));
            Assert.AreNotEqual(target, run.Deck[0].InstanceId);

            var hpRun = Open("EVT_BLOOD_ALTAR", "RUN-PM02-HP");
            hpRun.CurrentHp = 8;
            var hpPending = Select(hpRun, 1);
            Assert.IsTrue(hpPending.NeedsLethalConfirm);
            hpRun.MaxHp += 1;
            Assert.IsFalse(OfficialEventFlow.ConfirmLethal(hpRun, _data, hpRun.RunId, hpRun.CurrentNodeId, hpPending.Generation).Ok);
            Assert.AreEqual(8, hpRun.CurrentHp);
            Assert.AreEqual(0, hpRun.NodeBuffs.Count);

            var goldRun = Open("EVT_WANDER_MERCHANT", "RUN-PM02-GOLD");
            goldRun.CurrentHp = 4;
            goldRun.Gold = 2;
            var goldPending = Select(goldRun, 2);
            Assert.IsTrue(goldPending.NeedsLethalConfirm);
            goldRun.Gold = 3;
            Assert.IsFalse(OfficialEventFlow.ConfirmLethal(goldRun, _data, goldRun.RunId, goldRun.CurrentNodeId, goldPending.Generation).Ok);
            Assert.AreEqual(4, goldRun.CurrentHp);
            Assert.AreEqual(3, goldRun.Gold);

            var move = Open("EVT_BLOOD_ALTAR", "RUN-PM02-MOVE");
            move.CurrentHp = 8;
            var movePending = Select(move, 1);
            string oldNode = move.CurrentNodeId;
            int oldStage = move.StageIndex;
            move.StageIndex = oldStage == 0 ? 1 : 0;
            Assert.IsFalse(OfficialEventFlow.ConfirmLethal(move, _data, move.RunId, oldNode, movePending.Generation).Ok);
            move.StageIndex = oldStage;
            Assert.AreEqual(8, move.CurrentHp);
            Assert.AreEqual(0, move.NodeBuffs.Count);

            var cancel = Open("EVT_BLOOD_ALTAR", "RUN-PM02-CANCEL");
            cancel.CurrentHp = 8;
            var cancelPending = Select(cancel, 1);
            Assert.IsTrue(OfficialEventFlow.Cancel(cancel, _data, cancel.RunId, cancel.CurrentNodeId).Ok);
            Assert.IsFalse(OfficialEventFlow.ConfirmLethal(cancel, _data, cancel.RunId, cancel.CurrentNodeId, cancelPending.Generation).Ok);
            Assert.AreEqual(8, cancel.CurrentHp);

            var dup = Open("EVT_BLOOD_ALTAR", "RUN-PM02-DUP");
            dup.CurrentHp = 8;
            var dupPending = Select(dup, 1);
            var first = OfficialEventFlow.ConfirmLethal(dup, _data, dup.RunId, dup.CurrentNodeId, dupPending.Generation);
            Assert.IsTrue(first.Defeated);
            Assert.IsFalse(OfficialEventFlow.ConfirmLethal(dup, _data, dup.RunId, dup.CurrentNodeId, dupPending.Generation).Ok);
            Assert.AreEqual(0, dup.CurrentHp);
        }

        [Test]
        public void PmCheck03_GrantFailure_LeavesStateAndDoesNotConfirm()
        {
            var devil = Open("EVT_DEVIL_PACT", "RUN-PM03-DEVIL");
            foreach (var relicId in RelicCatalog.CreateOfficial().All.Where(r => r.Id.StartsWith("RD17-N", StringComparison.Ordinal)).Select(r => r.Id).ToList())
            {
                if (!devil.HasRelic(relicId))
                    devil.TryAcquireRelic(relicId, RelicAcquireChannel.Event, out _, out _);
            }
            int deck = devil.Deck.Count;
            int relics = devil.Relics.Count;
            long rng = Consumed(devil, 7);
            Assert.IsFalse(Select(devil, 2).Ok);
            AssertUnchanged(devil, devil.CurrentHp, devil.MaxHp, devil.Gold, deck, relics, 0, rng, false);
            Assert.IsFalse(devil.Deck.Any(c => c.CardId == "CUR_002" || c.CardId == "CUR_004"));

            var chest = Open("EVT_CURSED_CHEST", "RUN-PM03-CHEST");
            foreach (var relicId in RelicCatalog.CreateOfficial().All.Where(r => r.Id.StartsWith("RD17-N", StringComparison.Ordinal)).Select(r => r.Id).ToList())
            {
                if (!chest.HasRelic(relicId))
                    chest.TryAcquireRelic(relicId, RelicAcquireChannel.Event, out _, out _);
            }
            int chestDeck = chest.Deck.Count;
            int chestRelics = chest.Relics.Count;
            long chestRng = Consumed(chest, 7);
            Assert.IsFalse(Select(chest, 1).Ok);
            AssertUnchanged(chest, chest.CurrentHp, chest.MaxHp, chest.Gold, chestDeck, chestRelics, 0, chestRng, false);
            Assert.IsFalse(chest.Deck.Any(c => c.CardId == "CUR_003"));

            var altar = Open("EVT_BLOOD_ALTAR", "RUN-PM03-BUFF");
            altar.CurrentHp = 20;
            Assert.IsTrue(Select(altar, 1).Ok);
            Assert.AreEqual(12, altar.CurrentHp);
            Assert.AreEqual(1, altar.NodeBuffs.Count);
            Assert.IsTrue(altar.HasConfirmedNodeEffect(altar.CurrentNodeId));
            int buffs = altar.NodeBuffs.Count;
            Assert.IsFalse(Select(altar, 1).Ok);
            Assert.AreEqual(buffs, altar.NodeBuffs.Count);
            Assert.AreEqual(12, altar.CurrentHp);
        }

        [Test]
        public void PmCheck04_SpecialBattle_RequiresVictoryIdentity()
        {
            RunState battle = null;
            for (int seed = 1; seed <= 80 && battle == null; seed++)
            {
                var run = Open("EVT_SOUL_PRISON", "RUN-PM04-" + seed, seed);
                var result = Select(run, 1);
                if (result.NeedsSpecialBattle) battle = run;
                else if (result.NeedsCardChoice) Assert.IsTrue(Select(run, 1, skip: true).Ok);
            }
            Assert.IsNotNull(battle);
            var view = OfficialEventFlow.Inspect(battle, _data, battle.RunId, battle.CurrentNodeId);
            Assert.AreEqual("ENC.F1.N3", view.EncounterId);
            Assert.IsFalse(string.IsNullOrEmpty(view.BattleExecutionId));
            StringAssert.StartsWith(battle.CurrentNodeId, view.BattleExecutionId);
            Assert.AreNotEqual(battle.CurrentNodeId, view.EncounterId);

            int gold = battle.Gold;
            int hp = battle.CurrentHp;
            int deck = battle.Deck.Count;
            long rng = Consumed(battle, 7);
            Assert.IsFalse(OfficialEventFlow.ApplySpecialBattleVictory(battle, _data, battle.RunId, battle.CurrentNodeId, null, true).Ok);
            Assert.AreEqual(gold, battle.Gold);

            var unfinished = RunBattle.StartForced(battle, _data);
            var defeat = Victory(battle, view, OfficialSpecialBattleOutcome.Defeat);
            Assert.IsFalse(OfficialEventFlow.ApplySpecialBattleVictory(battle, _data, battle.RunId, battle.CurrentNodeId, null, true, defeat, unfinished).Ok);
            var incomplete = Victory(battle, view, OfficialSpecialBattleOutcome.Incomplete);
            Assert.IsFalse(OfficialEventFlow.ApplySpecialBattleVictory(battle, _data, battle.RunId, battle.CurrentNodeId, null, true, incomplete, unfinished).Ok);
            var aborted = Victory(battle, view, OfficialSpecialBattleOutcome.Aborted);
            Assert.IsFalse(OfficialEventFlow.ApplySpecialBattleVictory(battle, _data, battle.RunId, battle.CurrentNodeId, null, true, aborted, unfinished).Ok);
            Assert.IsTrue(OfficialEventFlow.NotifySpecialBattleAbort(battle, _data, battle.RunId, battle.CurrentNodeId).Ok);
            Assert.IsTrue(OfficialEventFlow.HasPendingSpecialBattle(battle, battle.CurrentNodeId));
            Assert.AreEqual(gold, battle.Gold);
            Assert.AreEqual(hp, battle.CurrentHp);
            Assert.AreEqual(deck, battle.Deck.Count);
            Assert.AreEqual(rng, Consumed(battle, 7));
            Assert.IsFalse(battle.HasConfirmedNodeEffect(battle.CurrentNodeId));

            var wrongExec = Victory(battle, view, OfficialSpecialBattleOutcome.Victory);
            wrongExec.ExecutionId = "OTHER";
            Assert.IsFalse(OfficialEventFlow.ApplySpecialBattleVictory(battle, _data, battle.RunId, battle.CurrentNodeId, null, true, wrongExec).Ok);
            var wrongNode = Victory(battle, view, OfficialSpecialBattleOutcome.Victory);
            wrongNode.NodeId = "F1-N9";
            Assert.IsFalse(OfficialEventFlow.ApplySpecialBattleVictory(battle, _data, battle.RunId, battle.CurrentNodeId, null, true, wrongNode).Ok);
            var wrongRun = Victory(battle, view, OfficialSpecialBattleOutcome.Victory);
            wrongRun.RunId = "OTHER";
            Assert.IsFalse(OfficialEventFlow.ApplySpecialBattleVictory(battle, _data, battle.RunId, battle.CurrentNodeId, null, true, wrongRun).Ok);
            Assert.AreEqual(gold, battle.Gold);
            Assert.IsTrue(OfficialEventFlow.HasPendingSpecialBattle(battle, battle.CurrentNodeId));

            var win = Victory(battle, view, OfficialSpecialBattleOutcome.Victory);
            Assert.IsFalse(OfficialEventFlow.ApplySpecialBattleVictory(battle, _data, battle.RunId, battle.CurrentNodeId, null, true, win).Ok);
            Assert.AreEqual(gold, battle.Gold);
            var settled = SettleVictory(battle);
            int hpAfterSettle = battle.CurrentHp;
            Assert.IsTrue(OfficialEventFlow.ApplySpecialBattleVictory(battle, _data, battle.RunId, battle.CurrentNodeId, null, true, win, settled).Ok);
            Assert.AreEqual(gold + 8, battle.Gold);
            Assert.AreEqual(Math.Min(battle.MaxHp, hpAfterSettle + 3), battle.CurrentHp);
            Assert.IsFalse(OfficialEventFlow.HasPendingSpecialBattle(battle, battle.CurrentNodeId));
            Assert.IsTrue(battle.HasConfirmedNodeEffect(battle.CurrentNodeId));
            Assert.IsFalse(OfficialEventFlow.ApplySpecialBattleVictory(battle, _data, battle.RunId, battle.CurrentNodeId, null, true, win).Ok);
            Assert.AreEqual(gold + 8, battle.Gold);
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

        private static OfficialSpecialBattleResult Victory(RunState run, OfficialEventResult view, OfficialSpecialBattleOutcome outcome)
        {
            return new OfficialSpecialBattleResult
            {
                RunId = run.RunId,
                NodeId = run.CurrentNodeId,
                EncounterId = view.EncounterId,
                ExecutionId = view.BattleExecutionId,
                Outcome = outcome
            };
        }

        [Test]
        public void PmCheck06_OfficialMapKind_AllowsEventAndRejectsOthers()
        {
            var run = NewRun("RUN-PM06");
            int eventPos = -1;
            int otherPos = -1;
            for (int i = 0; i < 9; i++)
            {
                var kind = run.Map.KindAt(1, i + 1);
                if (kind == NodeKind.Event && eventPos < 0) eventPos = i;
                if (kind != NodeKind.Event && otherPos < 0) otherPos = i;
            }
            Assert.GreaterOrEqual(eventPos, 0);
            Assert.GreaterOrEqual(otherPos, 0);

            run.StageIndex = eventPos;
            run.NodeEventIds[run.CurrentNodeId] = "EVT_CURSED_CHEST";
            var entered = OfficialEventFlow.Enter(run, _data, run.RunId, run.CurrentNodeId);
            Assert.IsTrue(entered.Ok, entered.Reason);

            run.StageIndex = otherPos;
            int gold = run.Gold;
            var rejected = OfficialEventFlow.Enter(run, _data, run.RunId, run.CurrentNodeId);
            Assert.IsFalse(rejected.Ok);
            Assert.AreEqual("not event", rejected.Reason);
            Assert.AreEqual(gold, run.Gold);

            var floor2 = NewRun("RUN-PM06-F2", floor: 2);
            floor2.NodeEventIds[floor2.CurrentNodeId] = "EVT_WANDER_MERCHANT";
            var floorBlocked = OfficialEventFlow.Enter(floor2, _data, floor2.RunId, floor2.CurrentNodeId);
            Assert.IsFalse(floorBlocked.Ok);
            Assert.AreEqual("floor", floorBlocked.Reason);

            bool sawMismatch = false;
            for (int seed = 1; seed <= 60 && !sawMismatch; seed++)
            {
                var probe = NewRun("RUN-PM06-SEED-" + seed, seed);
                for (int floor = 1; floor <= 5 && !sawMismatch; floor++)
                {
                    probe.Floor = floor;
                    for (int i = 0; i < 9; i++)
                    {
                        probe.StageIndex = i;
                        if (probe.Map.KindAt(floor, probe.Node) == NodeKind.Event && RunMap.KindOf(probe) != NodeKind.Event)
                        {
                            sawMismatch = true;
                            var ok = OfficialEventFlow.Enter(probe, _data, probe.RunId, probe.CurrentNodeId);
                            Assert.IsTrue(ok.Ok, ok.Reason + " " + probe.CurrentNodeId);
                            break;
                        }
                        if (probe.Map.KindAt(floor, probe.Node) != NodeKind.Event && RunMap.KindOf(probe) == NodeKind.Event)
                        {
                            sawMismatch = true;
                            var bad = OfficialEventFlow.Enter(probe, _data, probe.RunId, probe.CurrentNodeId);
                            Assert.IsFalse(bad.Ok);
                            Assert.AreEqual("not event", bad.Reason);
                            break;
                        }
                    }
                }
            }
            Assert.IsTrue(sawMismatch, "공식 맵과 고정 맵이 다른 칸을 확인한다");
        }

        [Test]
        public void PmCheck07_OfficialCorePath_IsOfficialEventFlow_LegacyRemainsAvailable()
        {
            var run = Open("EVT_FORGOTTEN_SHRINE", "RUN-PM07");
            run.CurrentHp = 40;
            Assert.IsTrue(Select(run, 1).Ok);
            Assert.AreEqual(52, run.CurrentHp);
            Assert.IsTrue(run.HasConfirmedNodeEffect(run.CurrentNodeId));
            Assert.IsFalse(run.IsNodeCompleted(run.CurrentNodeId));
            string completedId = run.CurrentNodeId;
            Assert.IsTrue(RunProgression.TryCompleteNode(run, run.RunId, completedId, out _));
            Assert.IsTrue(run.IsNodeCompleted(completedId));

            var legacy = NewRun("RUN-PM07-LEGACY", 77);
            legacy.StageIndex = 2;
            string id = EventFlow.Enter(legacy, _data);
            CollectionAssert.Contains(EventFlow.Implemented.ToList(), id);
            Assert.IsTrue(EventFlow.IsEnabled(legacy, _data, id, 3));
        }
    }
}
