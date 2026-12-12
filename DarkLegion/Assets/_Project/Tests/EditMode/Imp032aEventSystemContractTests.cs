using System;
using System.Collections.Generic;
using System.Linq;
using DarkLegion.Core;
using NUnit.Framework;

namespace DarkLegion.Tests.EditMode
{
    /// <summary>
    /// IMP-032A (#181) 공식 이벤트 8종 Core 계약.
    /// RD-12 §7~§9, RD-21 §21 T21-13·T21-14·T21-15 담당 범위.
    /// </summary>
    [Category("IMP-032A")]
    public class Imp032aEventSystemContractTests
    {
        private GameDataLoadResult _data;

        [SetUp]
        public void SetUp()
        {
            _data = GameDataLoader.Load(StageOneBattleSim.Data());
        }

        private static RunState NewRun(string runId = "RUN-032A", long seed = 32032L)
        {
            var meta = MetaSaveDTO.New();
            meta.UnlockedClasses.Add("ELE");
            meta.UnlockedClasses.Add("BEA");
            meta.UnlockedClasses.Add("HOL");
            var start = ClassSelectionFlow.TryStartNewRun(runId, seed, "NEC", RunStartProfile.FromMeta(meta));
            Assert.IsTrue(start.Started);
            var run = start.Run;
            StandOnEvent(run);
            return run;
        }

        private static void StandOnEvent(RunState run)
        {
            int prefer = run.StageIndex;
            run.StageIndex = 2;
            if (run.Map != null && run.Map.KindAt(run.Floor, run.Node) == NodeKind.Event) return;
            for (int i = 0; i < 9; i++)
            {
                run.StageIndex = i;
                if (run.Map != null && run.Map.KindAt(run.Floor, run.Node) == NodeKind.Event) return;
            }
            run.StageIndex = prefer;
            Assert.Fail("공식 맵에 이벤트 노드가 없다: " + run.Floor);
        }

        private RunState Open(string eventId, string runId = "RUN-032A", long seed = 32032L, int floor = 1)
        {
            var run = NewRun(runId, seed);
            run.Floor = floor;
            StandOnEvent(run);
            run.NodeEventIds[run.CurrentNodeId] = eventId;
            var entered = OfficialEventFlow.Enter(run, _data, run.RunId, run.CurrentNodeId);
            Assert.IsTrue(entered.Ok, entered.Reason);
            Assert.AreEqual(eventId, entered.EventId);
            return run;
        }

        private OfficialEventResult Select(RunState run, int option, int? card = null, bool skip = false, int? remove = null, int? mid = null)
        {
            return OfficialEventFlow.Select(run, _data, new OfficialEventRequest
            {
                RunId = run.RunId,
                NodeId = run.CurrentNodeId,
                Option = option,
                CardIndex = card,
                SkipCard = skip,
                RemoveInstanceId = remove,
                IntermediateChoice = mid
            });
        }

        private long EventConsumed(RunState run, int salt) =>
            run.EnsureRngStreams().ConsumedCountOf(RngStreamKey.ForEvent(run.Floor, run.StageIndex, salt));

        [Test]
        public void Check01_OfficialIds_AreTheEightApprovedEvents()
        {
            CollectionAssert.AreEqual(new[]
            {
                "EVT_DEVIL_PACT", "EVT_BLOOD_ALTAR", "EVT_CURSED_CHEST", "EVT_SOUL_PRISON",
                "EVT_WANDER_MERCHANT", "EVT_FORGOTTEN_SHRINE", "EVT_DARK_WAGER", "EVT_GRAVE_WHISPER"
            }, OfficialEventFlow.OfficialIds);
            CollectionAssert.DoesNotContain(OfficialEventFlow.OfficialIds, "EVT_SANCTUARY");
            CollectionAssert.DoesNotContain(OfficialEventFlow.OfficialIds, "EVT_REST");
        }

        [Test]
        public void Check01_FloorOneDraws_StayInsideOfficialFloorPool()
        {
            var seen = new HashSet<string>();
            for (int seed = 1; seed <= 40; seed++)
            {
                var run = NewRun("RUN-DRAW-" + seed, seed);
                var entered = OfficialEventFlow.Enter(run, _data, run.RunId, run.CurrentNodeId);
                Assert.IsTrue(entered.Ok, entered.Reason);
                seen.Add(entered.EventId);
                CollectionAssert.Contains(OfficialEventFlow.OfficialIds, entered.EventId);
                Assert.AreNotEqual("EVT_DARK_WAGER", entered.EventId);
                Assert.AreNotEqual("EVT_GRAVE_WHISPER", entered.EventId);
            }
            Assert.Greater(seen.Count, 1);
        }

        [Test]
        public void Check01_DevilPact_MaxHp29DisablesOption1_MaxHp30ClampsCurrentHp()
        {
            var blocked = Open("EVT_DEVIL_PACT", "RUN-T2113-A");
            blocked.MaxHp = 29;
            blocked.CurrentHp = 25;
            var options = OfficialEventFlow.Options(blocked, _data, blocked.RunId, blocked.CurrentNodeId);
            Assert.IsFalse(options[0].Enabled);
            int hp = blocked.CurrentHp;
            int max = blocked.MaxHp;
            Assert.IsFalse(Select(blocked, 1, skip: true).Ok);
            Assert.AreEqual(hp, blocked.CurrentHp);
            Assert.AreEqual(max, blocked.MaxHp);

            var run = Open("EVT_DEVIL_PACT", "RUN-T2113-B");
            run.MaxHp = 30;
            run.CurrentHp = 25;
            int deck = run.Deck.Count;
            var result = Select(run, 1, skip: true);
            Assert.IsTrue(result.Ok, result.Reason);
            Assert.AreEqual(22, run.MaxHp);
            Assert.AreEqual(22, run.CurrentHp);
            Assert.AreEqual(deck, run.Deck.Count);
            Assert.IsTrue(run.HasConfirmedNodeEffect(run.CurrentNodeId));
            Assert.IsFalse(run.IsNodeCompleted(run.CurrentNodeId));
        }

        [Test]
        public void Check01_DevilPact_Option2AddsCurseAndOneUnownedNormalRelic()
        {
            var run = Open("EVT_DEVIL_PACT", "RUN-DEVIL-2");
            int relics = run.Relics.Count;
            int deck = run.Deck.Count;
            var result = Select(run, 2);
            Assert.IsTrue(result.Ok, result.Reason);
            Assert.AreEqual(relics + 1, run.Relics.Count);
            Assert.AreEqual(deck + 1, run.Deck.Count);
            Assert.IsTrue(run.Deck.Any(c => c.CardId == "CUR_002" || c.CardId == "CUR_004"));
            Assert.IsFalse(Select(run, 2).Ok);
            Assert.AreEqual(relics + 1, run.Relics.Count);
        }

        [Test]
        public void Check01_DevilPact_Option3DeclineLeavesState()
        {
            var run = Open("EVT_DEVIL_PACT", "RUN-DEVIL-3");
            int hp = run.CurrentHp;
            int max = run.MaxHp;
            int gold = run.Gold;
            int deck = run.Deck.Count;
            Assert.IsTrue(Select(run, 3).Ok);
            Assert.AreEqual(hp, run.CurrentHp);
            Assert.AreEqual(max, run.MaxHp);
            Assert.AreEqual(gold, run.Gold);
            Assert.AreEqual(deck, run.Deck.Count);
        }

        [Test]
        public void Check01_BloodAltar_Option1CostsEightAndGrantsPinnedBuff()
        {
            var run = Open("EVT_BLOOD_ALTAR", "RUN-ALTAR-1");
            run.CurrentHp = 20;
            var view = OfficialEventFlow.Inspect(run, _data, run.RunId, run.CurrentNodeId);
            Assert.IsFalse(string.IsNullOrEmpty(view.AltarBuffOption1));
            var result = Select(run, 1);
            Assert.IsTrue(result.Ok, result.Reason);
            Assert.AreEqual(12, run.CurrentHp);
            Assert.AreEqual(1, run.NodeBuffs.Count);
            Assert.AreEqual(view.AltarBuffOption1, run.NodeBuffs[0].DefinitionId);
        }

        [Test]
        public void Check01_BloodAltar_HpBelowEightDisables_HpEightStaysEnabled()
        {
            var low = Open("EVT_BLOOD_ALTAR", "RUN-ALTAR-LOW");
            low.CurrentHp = 7;
            Assert.IsFalse(OfficialEventFlow.Options(low, _data, low.RunId, low.CurrentNodeId)[0].Enabled);

            var edge = Open("EVT_BLOOD_ALTAR", "RUN-ALTAR-EDGE");
            edge.CurrentHp = 8;
            Assert.IsTrue(OfficialEventFlow.Options(edge, _data, edge.RunId, edge.CurrentNodeId)[0].Enabled);
        }

        [Test]
        public void Check01_BloodAltar_Option2RemovesChosenCardThenGrantsBuff()
        {
            var run = Open("EVT_BLOOD_ALTAR", "RUN-ALTAR-2");
            int deck = run.Deck.Count;
            Assert.Greater(deck, 1);
            int id = run.Deck[0].InstanceId;
            var result = Select(run, 2, remove: id);
            Assert.IsTrue(result.Ok, result.Reason);
            Assert.AreEqual(deck - 1, run.Deck.Count);
            Assert.IsFalse(run.Deck.Any(c => c.InstanceId == id));
            Assert.AreEqual(1, run.NodeBuffs.Count);
        }

        [Test]
        public void Check01_CursedChest_Option2GrantsTwentyGold()
        {
            var run = Open("EVT_CURSED_CHEST", "RUN-CHEST-2");
            run.Gold = 3;
            Assert.IsTrue(Select(run, 2).Ok);
            Assert.AreEqual(23, run.Gold);
        }

        [Test]
        public void Check01_CursedChest_Option1GrantsUnownedRelic()
        {
            var run = Open("EVT_CURSED_CHEST", "RUN-CHEST-1");
            int relics = run.Relics.Count;
            Assert.IsTrue(Select(run, 1).Ok);
            Assert.AreEqual(relics + 1, run.Relics.Count);
        }

        [Test]
        public void Check01_SoulPrison_Option2HealsTwelve()
        {
            var run = Open("EVT_SOUL_PRISON", "RUN-SOUL-2");
            run.CurrentHp = 50;
            Assert.IsTrue(Select(run, 2).Ok);
            Assert.AreEqual(62, run.CurrentHp);
        }

        [Test]
        public void Check01_WanderMerchant_GoldAndHpBoundaries_T2113()
        {
            var poor = Open("EVT_WANDER_MERCHANT", "RUN-SHOP-19");
            poor.Gold = 19;
            Assert.IsFalse(OfficialEventFlow.Options(poor, _data, poor.RunId, poor.CurrentNodeId)[0].Enabled);
            Assert.IsFalse(Select(poor, 1, skip: true).Ok);
            Assert.AreEqual(19, poor.Gold);

            var paid = Open("EVT_WANDER_MERCHANT", "RUN-SHOP-20");
            paid.Gold = 20;
            Assert.IsTrue(Select(paid, 1, skip: true).Ok);
            Assert.AreEqual(0, paid.Gold);

            var low = Open("EVT_WANDER_MERCHANT", "RUN-SHOP-HP3");
            low.CurrentHp = 3;
            Assert.IsFalse(OfficialEventFlow.Options(low, _data, low.RunId, low.CurrentNodeId)[1].Enabled);

            var lethal = Open("EVT_WANDER_MERCHANT", "RUN-SHOP-HP4");
            lethal.CurrentHp = 4;
            int deck = lethal.Deck.Count;
            var pending = Select(lethal, 2);
            Assert.IsTrue(pending.NeedsLethalConfirm);
            Assert.AreEqual(4, lethal.CurrentHp);
            var dead = OfficialEventFlow.ConfirmLethal(lethal, _data, lethal.RunId, lethal.CurrentNodeId, pending.Generation);
            Assert.IsTrue(dead.Defeated);
            Assert.AreEqual(0, lethal.CurrentHp);
            Assert.AreEqual(RunOutcome.Defeat, lethal.Outcome);
            Assert.AreEqual(deck, lethal.Deck.Count);

            var live = Open("EVT_WANDER_MERCHANT", "RUN-SHOP-HP5");
            live.CurrentHp = 5;
            int before = live.Deck.Count;
            Assert.IsTrue(Select(live, 2).Ok);
            Assert.AreEqual(1, live.CurrentHp);
            Assert.AreEqual(before + 1, live.Deck.Count);
        }

        [Test]
        public void Check01_ForgottenShrine_HealAndGold_T2115()
        {
            var heal = Open("EVT_FORGOTTEN_SHRINE", "RUN-SHRINE-1");
            heal.CurrentHp = 40;
            Assert.IsTrue(Select(heal, 1).Ok);
            Assert.AreEqual(52, heal.CurrentHp);

            var two = Open("EVT_FORGOTTEN_SHRINE", "RUN-SHRINE-2");
            while (two.Deck.Count > 2) two.RemoveCard(two.Deck[two.Deck.Count - 1]);
            two.Gold = 0;
            Assert.AreEqual(2, two.Deck.Count);
            Assert.IsTrue(Select(two, 2, remove: two.Deck[0].InstanceId).Ok);
            Assert.AreEqual(1, two.Deck.Count);
            Assert.AreEqual(15, two.Gold);

            var last = Open("EVT_FORGOTTEN_SHRINE", "RUN-SHRINE-LAST");
            while (last.Deck.Count > 1) last.RemoveCard(last.Deck[last.Deck.Count - 1]);
            last.Gold = 4;
            var pending = Select(last, 2, remove: last.Deck[0].InstanceId);
            Assert.IsTrue(pending.NeedsLethalConfirm);
            Assert.AreEqual(1, last.Deck.Count);
            var dead = OfficialEventFlow.ConfirmLethal(last, _data, last.RunId, last.CurrentNodeId, pending.Generation);
            Assert.IsTrue(dead.Defeated);
            Assert.AreEqual(0, last.Deck.Count);
            Assert.AreEqual(4, last.Gold);
            Assert.AreEqual(RunOutcome.Defeat, last.Outcome);
        }

        [Test]
        public void Check01_GraveWhisper_Option2HealsTen_Option1AddsCurse()
        {
            var heal = Open("EVT_GRAVE_WHISPER", "RUN-GRAVE-2", floor: 4);
            heal.CurrentHp = 40;
            Assert.IsTrue(Select(heal, 2).Ok);
            Assert.AreEqual(50, heal.CurrentHp);

            var curse = Open("EVT_GRAVE_WHISPER", "RUN-GRAVE-1", floor: 4);
            int deck = curse.Deck.Count;
            Assert.IsTrue(Select(curse, 1, card: 0).Ok);
            Assert.AreEqual(deck + 2, curse.Deck.Count);
            Assert.IsTrue(curse.Deck.Any(c => c.CardId == "CUR_005"));
        }

        [Test]
        public void Check01_DarkWager_FailureFromEightReachesZero_T2114()
        {
            bool sawFailure = false;
            bool sawSuccess = false;
            for (int seed = 1; seed <= 80 && !(sawFailure && sawSuccess); seed++)
            {
                var run = Open("EVT_DARK_WAGER", "RUN-WAGER-" + seed, seed, 2);
                run.CurrentHp = 8;
                run.Gold = 0;
                int deck = run.Deck.Count;
                var pending = Select(run, 1);
                Assert.IsTrue(pending.NeedsLethalConfirm);
                Assert.AreEqual(8, run.CurrentHp);
                var result = OfficialEventFlow.ConfirmLethal(run, _data, run.RunId, run.CurrentNodeId, pending.Generation);
                if (result.NeedsIntermediateChoice)
                {
                    sawSuccess = true;
                    Assert.AreEqual(8, run.CurrentHp);
                    Assert.IsTrue(Select(run, 1, mid: 1).Ok);
                    Assert.AreEqual(20, run.Gold);
                    Assert.IsFalse(Select(run, 1, mid: 0).Ok);
                    Assert.AreEqual(20, run.Gold);
                }
                else if (result.Defeated)
                {
                    sawFailure = true;
                    Assert.AreEqual(0, run.CurrentHp);
                    Assert.AreEqual(RunOutcome.Defeat, run.Outcome);
                    Assert.AreEqual(deck, run.Deck.Count);
                    Assert.AreEqual(0, run.Gold);
                    Assert.IsFalse(run.HasConfirmedNodeEffect(run.CurrentNodeId));
                }
            }
            Assert.IsTrue(sawFailure, "50% failure branch");
            Assert.IsTrue(sawSuccess, "50% success branch");
        }

        [Test]
        public void Check02_ReentryAndInspect_DoNotRerollOrConsumeRng()
        {
            var run = Open("EVT_BLOOD_ALTAR", "RUN-PIN");
            var first = OfficialEventFlow.Inspect(run, _data, run.RunId, run.CurrentNodeId);
            long c1 = EventConsumed(run, 1);
            long c5 = EventConsumed(run, 5);
            long c0 = EventConsumed(run, 0);
            var again = OfficialEventFlow.Enter(run, _data, run.RunId, run.CurrentNodeId);
            var inspect = OfficialEventFlow.Inspect(run, _data, run.RunId, run.CurrentNodeId);
            Assert.AreEqual(first.EventId, again.EventId);
            Assert.AreEqual(first.AltarBuffOption1, inspect.AltarBuffOption1);
            Assert.AreEqual(first.AltarBuffOption2, inspect.AltarBuffOption2);
            CollectionAssert.AreEqual(first.CardChoices, inspect.CardChoices);
            Assert.AreEqual(c1, EventConsumed(run, 1));
            Assert.AreEqual(c5, EventConsumed(run, 5));
            Assert.AreEqual(c0, EventConsumed(run, 0));
        }

        [Test]
        public void Check02_SameSeed_ProducesSamePinnedCandidates()
        {
            var a = Open("EVT_BLOOD_ALTAR", "RUN-DET-A", 4242L);
            var b = Open("EVT_BLOOD_ALTAR", "RUN-DET-B", 4242L);
            var va = OfficialEventFlow.Inspect(a, _data, a.RunId, a.CurrentNodeId);
            var vb = OfficialEventFlow.Inspect(b, _data, b.RunId, b.CurrentNodeId);
            Assert.AreEqual(va.AltarBuffOption1, vb.AltarBuffOption1);
            Assert.AreEqual(va.AltarBuffOption2, vb.AltarBuffOption2);
            CollectionAssert.AreEqual(va.CardChoices, vb.CardChoices);
        }

        [Test]
        public void Check02_CancelAndInvalidChoice_DoNotConsumeRngOrChangeState()
        {
            var run = Open("EVT_WANDER_MERCHANT", "RUN-CANCEL");
            run.Gold = 5;
            long before = EventConsumed(run, 7);
            int gold = run.Gold;
            int hp = run.CurrentHp;
            Assert.IsFalse(Select(run, 1, skip: true).Ok);
            Assert.IsFalse(Select(run, 9).Ok);
            var cancel = OfficialEventFlow.Cancel(run, _data, run.RunId, run.CurrentNodeId);
            Assert.IsTrue(cancel.Ok);
            Assert.AreEqual(before, EventConsumed(run, 7));
            Assert.AreEqual(gold, run.Gold);
            Assert.AreEqual(hp, run.CurrentHp);
            var pinned = OfficialEventFlow.Inspect(run, _data, run.RunId, run.CurrentNodeId);
            Assert.AreEqual("EVT_WANDER_MERCHANT", pinned.EventId);
        }

        [Test]
        public void Check03_InvalidTargetAndDuplicate_LeaveStateUnchanged()
        {
            var run = Open("EVT_BLOOD_ALTAR", "RUN-BAD");
            int deck = run.Deck.Count;
            int hp = run.CurrentHp;
            Assert.IsFalse(Select(run, 2, remove: 99999).Ok);
            Assert.AreEqual(deck, run.Deck.Count);
            Assert.AreEqual(hp, run.CurrentHp);
            Assert.IsFalse(run.HasConfirmedNodeEffect(run.CurrentNodeId));

            Assert.IsTrue(Select(run, 3).Ok);
            int gold = run.Gold;
            Assert.IsFalse(Select(run, 2, remove: run.Deck[0].InstanceId).Ok);
            Assert.AreEqual(deck, run.Deck.Count);
            Assert.AreEqual(gold, run.Gold);
        }

        [Test]
        public void Check03_WrongIdsCompletedNodeAndDeath_AreRejected()
        {
            var run = Open("EVT_CURSED_CHEST", "RUN-GUARD");
            int gold = run.Gold;
            var wrongRun = OfficialEventFlow.Select(run, _data, new OfficialEventRequest { RunId = "OTHER", NodeId = run.CurrentNodeId, Option = 2 });
            Assert.IsFalse(wrongRun.Ok);
            var wrongNode = OfficialEventFlow.Select(run, _data, new OfficialEventRequest { RunId = run.RunId, NodeId = "F1-N6", Option = 2 });
            Assert.IsFalse(wrongNode.Ok);
            Assert.AreEqual(gold, run.Gold);

            run.CurrentHp = 0;
            run.Outcome = RunOutcome.Defeat;
            Assert.IsFalse(Select(run, 2).Ok);
            Assert.AreEqual(gold, run.Gold);
        }

        [Test]
        public void Check03_RelicGrantFailure_DoesNotApplyCurse()
        {
            var run = Open("EVT_DEVIL_PACT", "RUN-RELIC-FAIL");
            var sessionRelicCount = run.Relics.Count;
            int deck = run.Deck.Count;
            // 고정된 유물을 이미 보유하면 선택 불가다.
            var view = OfficialEventFlow.Inspect(run, _data, run.RunId, run.CurrentNodeId);
            Assert.IsTrue(view.Ok);
            foreach (var id in RelicCatalog.CreateOfficial().All.Where(r => r.Id.StartsWith("RD17-N", StringComparison.Ordinal)).Select(r => r.Id).ToList())
            {
                if (!run.HasRelic(id))
                    run.TryAcquireRelic(id, RelicAcquireChannel.Event, out _, out _);
            }
            Assert.IsFalse(OfficialEventFlow.Options(run, _data, run.RunId, run.CurrentNodeId)[1].Enabled);
            Assert.IsFalse(Select(run, 2).Ok);
            Assert.AreEqual(deck, run.Deck.Count);
            Assert.GreaterOrEqual(run.Relics.Count, sessionRelicCount);
            Assert.IsFalse(run.Deck.Any(c => c.CardId == "CUR_002" || c.CardId == "CUR_004"));
        }

        [Test]
        public void Check04_LethalRequest_CancelAndStaleConfirm_DoNotApply()
        {
            var run = Open("EVT_BLOOD_ALTAR", "RUN-LETHAL");
            run.CurrentHp = 8;
            var pending = Select(run, 1);
            Assert.IsTrue(pending.NeedsLethalConfirm);
            Assert.AreEqual(8, run.CurrentHp);
            Assert.AreEqual(0, run.NodeBuffs.Count);
            Assert.IsTrue(OfficialEventFlow.Cancel(run, _data, run.RunId, run.CurrentNodeId).Ok);
            Assert.AreEqual(8, run.CurrentHp);
            Assert.AreEqual(0, run.NodeBuffs.Count);
            Assert.IsFalse(OfficialEventFlow.ConfirmLethal(run, _data, run.RunId, run.CurrentNodeId, pending.Generation).Ok);
            Assert.AreEqual(8, run.CurrentHp);

            var again = Select(run, 1);
            Assert.IsTrue(again.NeedsLethalConfirm);
            run.CurrentHp = 9;
            Assert.IsFalse(OfficialEventFlow.ConfirmLethal(run, _data, run.RunId, run.CurrentNodeId, again.Generation).Ok);
            Assert.AreEqual(9, run.CurrentHp);
            Assert.AreEqual(0, run.NodeBuffs.Count);

            run.CurrentHp = 8;
            var ready = Select(run, 1);
            var done = OfficialEventFlow.ConfirmLethal(run, _data, run.RunId, run.CurrentNodeId, ready.Generation);
            Assert.IsTrue(done.Defeated);
            Assert.AreEqual(0, run.CurrentHp);
            Assert.AreEqual(0, run.NodeBuffs.Count);
            Assert.IsFalse(OfficialEventFlow.ConfirmLethal(run, _data, run.RunId, run.CurrentNodeId, ready.Generation).Ok);
            Assert.IsFalse(Select(run, 3).Ok);
            Assert.IsFalse(RunProgression.TryCompleteNode(run, run.RunId, run.CurrentNodeId, out _));
        }

        [Test]
        public void Check05_SoulPrisonBattle_DelegatesAndBlocksDuplicateAndCompletion()
        {
            RunState battle = null;
            string last = null;
            for (int seed = 1; seed <= 80 && battle == null; seed++)
            {
                var run = Open("EVT_SOUL_PRISON", "RUN-BATTLE-" + seed, seed);
                var result = Select(run, 1);
                last = result.Reason + " card=" + result.NeedsCardChoice + " battle=" + result.NeedsSpecialBattle + " ok=" + result.Ok + " cards=" + result.CardChoices.Count;
                if (result.NeedsSpecialBattle) battle = run;
                else if (result.NeedsCardChoice)
                    Assert.IsTrue(Select(run, 1, skip: true).Ok);
            }
            Assert.IsNotNull(battle, "battle branch " + last);
            Assert.IsTrue(OfficialEventFlow.HasPendingSpecialBattle(battle, battle.CurrentNodeId));
            Assert.AreEqual("ENC.F1.N3", OfficialEventFlow.Inspect(battle, _data, battle.RunId, battle.CurrentNodeId).EncounterId);
            Assert.IsFalse(Select(battle, 2).Ok);
            Assert.IsFalse(RunProgression.TryCompleteNode(battle, battle.RunId, battle.CurrentNodeId, out _));
            Assert.IsFalse(battle.HasConfirmedNodeEffect(battle.CurrentNodeId));

            long before = EventConsumed(battle, 7);
            Assert.IsTrue(OfficialEventFlow.NotifySpecialBattleAbort(battle, _data, battle.RunId, battle.CurrentNodeId).Ok);
            Assert.AreEqual(before, EventConsumed(battle, 7));
            Assert.IsTrue(OfficialEventFlow.HasPendingSpecialBattle(battle, battle.CurrentNodeId));
            Assert.IsFalse(Select(battle, 1).Ok);

            int gold = battle.Gold;
            int deck = battle.Deck.Count;
            var view = OfficialEventFlow.Inspect(battle, _data, battle.RunId, battle.CurrentNodeId);
            var victory = new OfficialSpecialBattleResult
            {
                RunId = battle.RunId,
                NodeId = battle.CurrentNodeId,
                EncounterId = view.EncounterId,
                ExecutionId = view.BattleExecutionId,
                Outcome = OfficialSpecialBattleOutcome.Victory
            };
            Assert.IsFalse(OfficialEventFlow.ApplySpecialBattleVictory(battle, _data, battle.RunId, battle.CurrentNodeId, null, true).Ok);
            Assert.AreEqual(gold, battle.Gold);
            var settled = SettleVictory(battle);
            var win = OfficialEventFlow.ApplySpecialBattleVictory(battle, _data, battle.RunId, battle.CurrentNodeId, null, true, victory, settled);
            Assert.IsTrue(win.Ok, win.Reason);
            Assert.AreEqual(gold + 8, battle.Gold);
            Assert.AreEqual(deck, battle.Deck.Count);
            Assert.IsFalse(OfficialEventFlow.HasPendingSpecialBattle(battle, battle.CurrentNodeId));
            Assert.IsTrue(battle.HasConfirmedNodeEffect(battle.CurrentNodeId));
            Assert.IsFalse(OfficialEventFlow.ApplySpecialBattleVictory(battle, _data, battle.RunId, battle.CurrentNodeId, null, true, victory, settled).Ok);
            Assert.AreEqual(gold + 8, battle.Gold);
            Assert.IsTrue(RunProgression.TryCompleteNode(battle, battle.RunId, battle.CurrentNodeId, out var complete), "complete after reward");
            Assert.IsTrue(complete != null);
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

        [Test]
        public void Check05_LeaveDoesNotCompleteNode_AndLegacyEventFlowStillWorks()
        {
            var run = Open("EVT_SOUL_PRISON", "RUN-LEGACY");
            Assert.IsTrue(Select(run, 3).Ok);
            Assert.IsFalse(run.IsNodeCompleted(run.CurrentNodeId));

            var legacy = NewRun("RUN-LEGACY-FLOW", 77);
            legacy.StageIndex = 2;
            string id = EventFlow.Enter(legacy, _data);
            CollectionAssert.Contains(EventFlow.Implemented.ToList(), id);
            Assert.IsTrue(EventFlow.IsEnabled(legacy, _data, id, 3));
        }
    }
}
