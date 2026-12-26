using System;
using System.Linq;
using DarkLegion.Core;
using NUnit.Framework;

namespace DarkLegion.Tests.EditMode
{
    /// <summary>
    /// 런 저장 왕복 (#47, PR #89의 1단계 RunState 변환, D-67). 기대 시드·위치는 손으로 계산한다.
    /// 노드 시드 = (RngSeed * 31 + Floor) * 31 + StageIndex (`14` §3).
    /// </summary>
    [Category("Stage1")]
    public class RunSaveTests
    {
        [Test]
        public void DeathCrown_ResumedBattleKeepsRelicButStartsWithoutPendingDamage()
        {
            var data = StageOneBattleSim.Loaded();
            var run = RunFlow.NewRun("DEATH-CROWN", 7, "NEC", 80,
                new[] { "NEC_MON_001", "NEC_MON_001" }, new[] { "REL_LEG_001" }, mode: RunMode.FiveFloors);
            for (int i = 0; i < 27; i++) RunFlow.CompleteNode(run);
            var battle = RunBattle.Start(run, data);
            SummonPair(battle);
            Assert.AreEqual(BattleOutcome.Victory, battle.EvaluateOutcome(80, 0));
            RunBattle.Finish(run, battle);
            RunFlow.CompleteNode(run);

            var restored = RunSave.Restore(SaveJson.Read(SaveJson.Write(RunSave.Capture(run, RunSavePhase.Map))));
            var resumed = RunBattle.Start(restored, data);
            var attacker = SummonPair(resumed, sacrifice: false);
            var target = new RuntimeEnemy("CROWN-TARGET", "TEST", 100, 0, 0, false);
            new DamageAction { Source = attacker, Target = target, IsAttack = true, BaseDamage = 3 }.Execute(resumed);
            Assert.AreEqual(97, target.CurrentHP);
            SacrificeTestSupport.SacrificeByEffect(resumed, (RuntimeMonster)resumed.Field.At(TeamType.Player, SlotPosition.Middle));
            new DamageAction { Source = attacker, Target = target, IsAttack = true, BaseDamage = 3 }.Execute(resumed);
            Assert.AreEqual(91, target.CurrentHP);

            RuntimeMonster SummonPair(BattleContext ctx, bool sacrifice = true)
            {
                ctx.StartPlayerTurn();
                var cards = ctx.Player.Deck.Hand.ToArray();
                Assert.AreEqual(PlayResult.Ok, ctx.PlayCard(cards[0], null, SlotPosition.Front));
                Assert.AreEqual(PlayResult.Ok, ctx.PlayCard(cards[1], null, SlotPosition.Middle));
                ctx.Queue.Process();
                if (sacrifice)
                {
                    SacrificeTestSupport.SacrificeByEffect(ctx, (RuntimeMonster)ctx.Field.At(TeamType.Player, SlotPosition.Middle));
                }
                return (RuntimeMonster)ctx.Field.At(TeamType.Player, SlotPosition.Front);
            }
        }

        [Test]
        public void ImmortalCandle_UsageCommitsOnlyWithTheBattleResult()
        {
            var data = StageOneBattleSim.Loaded();
            var run = RunFlow.NewRun("IMMORTAL-CANDLE", 7, "NEC", 80, new[] { "NEC_MON_001" },
                new[] { "REL_RARE_001" }, mode: RunMode.FiveFloors);
            for (int i = 0; i < 27; i++) RunFlow.CompleteNode(run);
            var checkpoint = SaveJson.Write(RunSave.Capture(run, RunSavePhase.BattleEntry));

            // IMP-024B: 부활은 사망 개체를 되살리지 않고 같은 카드의 새 개체를 놓는다 (RD08-Z03). 부활 여부는 같은 카드의 살아 있는 개체로 본다.
            var original = RunBattle.Start(run, data);
            Assert.IsTrue(KillSummonedMonsterAndCheckRevived(original));
            var replay = RunBattle.Start(RunSave.Restore(SaveJson.Read(checkpoint)), data);
            Assert.IsTrue(KillSummonedMonsterAndCheckRevived(replay));

            Assert.AreEqual(BattleOutcome.Victory, original.EvaluateOutcome(80, 0));
            RunBattle.Finish(run, original);
            var pending = RunSave.CaptureRewardPending(run, RewardFlow.ForBattle(run, NodeKind.Battle, data));
            var store = new SaveFileStore("save", new MemorySaveFileSystem());
            Assert.IsTrue(store.SaveRun(pending));
            Assert.IsTrue(store.ConfirmRewardAndPersist(pending, null, null));
            var restored = RunSave.Restore(store.LoadRun());
            Assert.AreEqual("F4-N2", restored.CurrentNodeId);
            Assert.IsTrue(restored.RelicUsedThisRun["REL_RARE_001"]);
            Assert.IsFalse(KillSummonedMonsterAndCheckRevived(RunBattle.Start(restored, data)));

            bool KillSummonedMonsterAndCheckRevived(BattleContext battle)
            {
                battle.StartPlayerTurn();
                Assert.AreEqual(PlayResult.Ok, battle.PlayCard(battle.Player.Deck.Hand.Single(), null, SlotPosition.Front));
                battle.Queue.Process();
                var ally = (RuntimeMonster)battle.Field.At(TeamType.Player, SlotPosition.Front);
                battle.Queue.EnqueueMain(new DamageAction { Target = ally, BaseDamage = 99, IsStatusTick = true });
                battle.Queue.Process();
                Assert.IsTrue(ally.IsDead);
                return battle.Allies.Any(a => !a.IsDead && ReferenceEquals(a.SourceCard, ally.SourceCard));
            }
        }

        [Test]
        public void BloodSeal_FusionOriginFlagSurvivesSaveAndAppliesHpBonusOnSummon()
        {
            var data = StageOneBattleSim.Loaded();
            var run = RunFlow.NewRun("BLOOD-SEAL", 7, "NEC", 80, new[] { "NEC_MON_013" },
                new[] { "REL_BOSS_3F" }, mode: RunMode.FiveFloors);
            run.Deck.Single().FromFusion = true;
            for (int i = 0; i < 27; i++) RunFlow.CompleteNode(run);
            Assert.AreEqual("F4-N1", run.CurrentNodeId);
            var battle = RunBattle.Start(run, data);
            battle.StartPlayerTurn();
            battle.Player.CurrentCrystal = 3;
            Assert.AreEqual(PlayResult.Ok, battle.PlayCard(battle.Player.Deck.Hand.Single(), null, SlotPosition.Front));
            battle.Queue.Process();
            var original = (RuntimeMonster)battle.Field.At(TeamType.Player, SlotPosition.Front);
            Assert.AreEqual((23, 23), (original.MaxHP.FinalValue, original.CurrentHP));

            Assert.AreEqual(BattleOutcome.Victory, battle.EvaluateOutcome(80, 0));
            RunBattle.Finish(run, battle);
            var pending = RunSave.CaptureRewardPending(run, RewardFlow.ForBattle(run, NodeKind.Battle, data));
            var store = new SaveFileStore("save", new MemorySaveFileSystem());
            Assert.IsTrue(store.SaveRun(pending));
            Assert.IsTrue(store.ConfirmRewardAndPersist(pending, null, null));
            var restored = RunSave.Restore(store.LoadRun());
            Assert.AreEqual("F4-N2", restored.CurrentNodeId);
            var saved = restored.Deck.Single();
            Assert.IsTrue(saved.FromFusion);

            var resumed = RunBattle.Start(restored, data);
            resumed.StartPlayerTurn();
            var card = resumed.Player.Deck.Hand.Single();
            Assert.IsTrue(card.FromFusion);
            resumed.Player.CurrentCrystal = 3;
            Assert.AreEqual(PlayResult.Ok, resumed.PlayCard(card, null, SlotPosition.Front));
            resumed.Queue.Process();
            var resummoned = (RuntimeMonster)resumed.Field.At(TeamType.Player, SlotPosition.Front);
            Assert.AreNotSame(original, resummoned);
            Assert.AreEqual((23, 23), (resummoned.MaxHP.FinalValue, resummoned.CurrentHP));
        }

        [Test]
        public void F5Curse_HandUiAllowsVoidButNotUnplayableCurses()
        {
            var run = RunFlow.NewRun("CURSE-UI", 7, "NEC", 80,
                new[] { "CUR_001", "CUR_002" }, Array.Empty<string>(), mode: RunMode.FiveFloors);
            var session = BattleScreenSession.Start(run, StageOneBattleSim.Loaded());
            session.Context.Player.CurrentCrystal = 3;
            var hand = session.Capture().Hand;
            var playable = hand.Single(c => c.CardId == "CUR_001");
            var unplayable = hand.Single(c => c.CardId == "CUR_002");
            Assert.IsTrue(playable.Playable);
            Assert.IsFalse(unplayable.Playable);
            Assert.IsFalse(session.TryPlay(unplayable.InstanceId, null));
            Assert.IsTrue(session.TryPlay(playable.InstanceId, null));
            Assert.AreEqual(2, session.Context.Player.CurrentCrystal);
            Assert.AreEqual(playable.InstanceId, session.Context.Player.Deck.ExhaustPile.Single().InstanceId);
        }

        [Test]
        public void T7_28_F5Curse_StaysInBattleAndPreservesExistingRunCurse()
        {
            var data = StageOneBattleSim.Loaded();
            var run = RunFlow.NewRun("F5-CURSE", 7, "NEC", 80, StageOneBattleSim.NecStartDeck,
                Array.Empty<string>(), mode: RunMode.FiveFloors);
            for (int i = 0; i < 44; i++) RunFlow.CompleteNode(run);
            var existing = run.AddCard("CUR_001");
            var checkpoint = SaveJson.Write(RunSave.Capture(run, RunSavePhase.BattleEntry));
            var battle = RunBattle.Start(run, data);
            var boss = battle.Enemies.Single(e => e.DataId == "ENE_5F_BOS_001");
            var step = data.BossPatterns.Get(boss.DataId).Single(s => s.Action == "AddCurseCard");

            battle.BeginTurn();
            var action = step.ToActions(boss.DataId).Single();
            EnemyAi.Execute(battle, boss, action);
            EnemyAi.Execute(battle, boss, action);
            battle.Queue.Process();
            var first = battle.Player.Deck.DrawPile.Single(c => c.CardId == "CUR_001" && c.InstanceId != existing.InstanceId);
            Assert.AreEqual(1, first.Cost);
            Assert.IsTrue(first.ExhaustOnUse);
            Assert.AreEqual(action.ActionId, first.CreationEffectId);
            Assert.IsFalse(first.IsFromRunDeck);

            battle.BeginTurn();
            EnemyAi.Execute(battle, boss, step.ToActions(boss.DataId).Single());
            battle.Queue.Process();
            var added = battle.Player.Deck.DrawPile.Where(c => c.CardId == "CUR_001" && c.InstanceId != existing.InstanceId).ToArray();
            Assert.AreEqual(2, added.Select(c => c.InstanceId).Distinct().Count());
            battle.Player.Deck.Draw(20);
            battle.State = BattleState.PlayerPhase;
            battle.Player.CurrentCrystal = 3;
            Assert.AreEqual(PlayResult.Ok, battle.PlayCard(first, null));
            battle.Queue.Process();
            Assert.AreEqual(2, battle.Player.CurrentCrystal);
            CollectionAssert.Contains(battle.Player.Deck.ExhaustPile, first);

            var restarted = RunBattle.Start(RunSave.Restore(SaveJson.Read(checkpoint)), data);
            CollectionAssert.AreEqual(new[] { existing.InstanceId },
                restarted.Player.Deck.DrawPile.Where(c => c.CardId == "CUR_001").Select(c => c.InstanceId));
            Assert.AreEqual(1, run.Deck.Count(c => c.CardId == "CUR_001"));

            Assert.AreEqual(BattleOutcome.Victory, battle.EvaluateOutcome(battle.Player.CurrentHP, 0));
            RunBattle.Finish(run, battle);
            RunBattle.Finish(run, battle);
            var saved = RunSave.Restore(SaveJson.Read(SaveJson.Write(RunSave.Capture(run, RunSavePhase.Map))));
            CollectionAssert.AreEqual(new[] { existing.InstanceId },
                saved.Deck.Where(c => c.CardId == "CUR_001").Select(c => c.InstanceId));
            Assert.IsFalse(battle.Player.Deck.ExhaustPile.Contains(first));
            Assert.IsFalse(added.Any(c => battle.Ids.ValidateBattleCardReference(c.BattleCardId.Value).IsValid));
            Assert.Greater(saved.NextCardInstanceId, added.Max(c => c.InstanceId));
        }

        [Test]
        public void T7_16_RunCardExhaustedInBattleReturnsInNextBattle()
        {
            var run = RunFlow.NewRun("EXHAUST", 7, "NEC", 80,
                new[] { "NEC_ACT_002" }, Array.Empty<string>());
            var original = run.Deck.Single();
            var data = StageOneBattleSim.Loaded();
            var first = RunBattle.Start(run, data);
            first.StartPlayerTurn();
            var card = first.Player.Deck.Hand.Single();
            Assert.AreEqual(PlayResult.Ok, first.PlayCard(card, null));
            first.Queue.Process();
            Assert.AreEqual(CardZone.ExhaustPile, card.Zone);
            Assert.IsEmpty(first.Player.Deck.Draw(1));
            Assert.AreEqual(BattleOutcome.Victory, first.EvaluateOutcome(80, 0));
            RunBattle.Finish(run, first);
            Assert.AreSame(original, run.Deck.Single());
            var next = RunBattle.Start(run, data);
            var rebuilt = next.Player.Deck.DrawPile.Single();
            Assert.AreNotSame(card, rebuilt);
            Assert.AreEqual(original.InstanceId, rebuilt.InstanceId);
            Assert.IsTrue(rebuilt.ExhaustOnUse);
        }

        [Test]
        public void PROG_07_MapAndBattleEntryJsonRestoreSameRunAndBossOpening()
        {
            var data = StageOneBattleSim.Loaded();
            var run = Floor2BossEntry();
            // 시드 7, 2층, StageIndex 8: (7 * 31 + 2) * 31 + 8 = 6797
            Assert.AreEqual(6797, run.NodeSeed);
            Assert.AreEqual("F2-N9", run.CurrentNodeId);

            var map = SaveJson.Read(SaveJson.Write(RunSave.Capture(run, RunSavePhase.Map)));
            var battle = SaveJson.Read(SaveJson.Write(RunSave.Capture(run, RunSavePhase.BattleEntry)));
            Assert.AreEqual(RunSavePhase.Map, map.Phase);
            Assert.AreEqual(RunSavePhase.BattleEntry, battle.Phase);
            Assert.IsNull(map.Reward);
            Assert.IsNull(battle.Reward);

            var fromMap = RunSave.Restore(map);
            var fromBattle = RunSave.Restore(battle);
            AssertRun(fromMap);
            AssertRun(fromBattle);
            Assert.AreEqual(6797, fromBattle.NodeSeed);

            var first = Opening(run, data);
            var again = Opening(fromBattle, data);
            CollectionAssert.AreEqual(first.Hand, again.Hand);
            Assert.AreEqual("ENE_2F_BOS_001", first.BossId);
            Assert.AreEqual(first.BossId, again.BossId);
            Assert.AreEqual(first.Intent, again.Intent);
            Assert.AreEqual(first.ActionId, again.ActionId);
            Assert.AreEqual(5, first.Hand.Length);
        }

        [Test]
        public void F4Aura_BattleEntryResumeRestartsAura()
        {
            var data = StageOneBattleSim.Loaded();
            var run = RunFlow.NewRun("F4-AURA", 7, "NEC", 80, StageOneBattleSim.NecStartDeck,
                Array.Empty<string>(), mode: RunMode.FiveFloors);
            for (int i = 0; i < 35; i++) RunFlow.CompleteNode(run);
            Assert.AreEqual("F4-N9", run.CurrentNodeId);
            var checkpoint = SaveJson.Write(RunSave.Capture(run, RunSavePhase.BattleEntry));
            var battle = RunBattle.Start(run, data);
            AssertF4AuraStarts(battle);
            var resumed = RunBattle.Start(RunSave.Restore(SaveJson.Read(checkpoint)), data);
            AssertF4AuraStarts(resumed);
        }

        private static void AssertF4AuraStarts(BattleContext battle)
        {
            var boss = battle.Enemies.Single(e => e.DataId == "ENE_4F_BOS_001");
            Assert.AreEqual(0, boss.ExecuteAuraTurns);
            boss.CurrentHP = 40;
            battle.StartPlayerTurn();
            battle.EndPlayerTurn();
            Assert.AreEqual(2, boss.ExecuteAuraTurns);
        }

        [Test]
        public void SaveJson_RoundTripsLargeRunSeedExactly_InVersionOneNumericFormat()
        {
            const long seed = 638995968123456789L;
            var run = RunFlow.NewRun("RUN-LONG-SEED", seed, "NEC", 80,
                StageOneBattleSim.NecStartDeck, new[] { "REL_BLOOD_CHALICE" });
            string json = SaveJson.Write(RunSave.Capture(run, RunSavePhase.Map));

            StringAssert.Contains("\"RngSeed\":638995968123456789", json);
            var restored = RunSave.Restore(SaveJson.Read(json));

            Assert.AreEqual(seed, restored.RngSeed);
        }

        [Test]
        public void SaveJson_RoundTripsPersistentRunAndShopFields()
        {
            var run = RunFlow.NewRun("RUN-EXTRA", 21, "NEC", 80, StageOneBattleSim.NecStartDeck, new[] { "REL_BLOOD_CHALICE" });
            run.RelicUsedThisRun["REL_BLOOD_CHALICE"] = true;
            run.RelicCounters["REL_BLOOD_CHALICE"] = 3;
            run.FreeFusionUsed = true;
            run.FreeFusionPending = true;
            run.Consumables.Add("CON_TEST");
            run.ShopRemovalsUsed = 1;
            run.Shop = new ShopVisitDTO { PurchasedSlots = { 0, 5 }, RefreshCount = 2 };

            var restored = RunSave.Restore(SaveJson.Read(SaveJson.Write(RunSave.Capture(run, RunSavePhase.Map))));

            Assert.IsTrue(restored.RelicUsedThisRun["REL_BLOOD_CHALICE"]);
            Assert.AreEqual(3, restored.RelicCounters["REL_BLOOD_CHALICE"]);
            Assert.IsTrue(restored.FreeFusionUsed);
            Assert.IsTrue(restored.FreeFusionPending);
            CollectionAssert.AreEqual(new[] { "CON_TEST" }, restored.Consumables);
            Assert.AreEqual(1, restored.ShopRemovalsUsed);
            CollectionAssert.AreEqual(new[] { 0, 5 }, restored.Shop.PurchasedSlots);
            Assert.AreEqual(2, restored.Shop.RefreshCount);
        }

        [Test]
        public void SaveJson_ReadsExistingVersionOneNumericSeed()
        {
            var run = RunSave.Restore(SaveJson.Read(VersionOneSaveJson(7)));

            Assert.AreEqual(7L, run.RngSeed);
            Assert.AreEqual("F1-N1", run.CurrentNodeId);
        }

        [Test]
        public void RestPending_RoundTripsAppliedHealingWithoutApplyingItAgain()
        {
            var run = RunFlow.NewRun("RUN-REST", 19, "NEC", 80, StageOneBattleSim.NecStartDeck, new[] { "REL_BLOOD_CHALICE" });
            run.StageIndex = 7;
            run.CurrentHp = 74;
            var result = new RestScreenResult { NodeId = run.CurrentNodeId, Healed = true, HpBefore = 50, HpAfter = 74, MaxHp = run.MaxHp };
            var saved = SaveJson.Read(SaveJson.Write(RunSave.CaptureRest(run, result)));
            var restored = RunSave.Restore(saved);
            Assert.AreEqual(RunSavePhase.RestPending, saved.Phase);
            Assert.AreEqual(74, restored.CurrentHp);
            Assert.IsTrue(saved.Rest.Healed);
            Assert.AreEqual(50, saved.Rest.HpBefore);
            Assert.AreEqual(74, saved.Rest.HpAfter);
        }

        [Test]
        public void RestPending_PreservesLegacyUpgradeFieldsWithoutUpgradingAnotherTime()
        {
            var run = RunFlow.NewRun("RUN-REST-UPGRADE", 20, "NEC", 80, StageOneBattleSim.NecStartDeck, new[] { "REL_BLOOD_CHALICE" });
            run.StageIndex = 7;
            var card = run.Deck[0];
            card.Upgraded = true;
            var legacySave = RunSave.Capture(run, RunSavePhase.Map);
            legacySave.Phase = RunSavePhase.RestPending;
            legacySave.Rest = new RestPendingDTO
            {
                NodeId = run.CurrentNodeId,
                Upgraded = true,
                HpBefore = run.CurrentHp,
                HpAfter = run.CurrentHp,
                MaxHp = run.MaxHp,
                UpgradedInstanceId = card.InstanceId,
                UpgradedCardId = card.CardId
            };
            string json = SaveJson.Write(legacySave);
            var save = SaveJson.Read(json);
            Assert.AreEqual(json, SaveJson.Write(save), "기존 강화 완료 휴식 저장 원문 보존");
            Assert.IsTrue(save.Rest.Upgraded);
            Assert.AreEqual(card.InstanceId, save.Rest.UpgradedInstanceId);
            Assert.AreEqual(card.CardId, save.Rest.UpgradedCardId);

            var restored = RunSave.Restore(save);
            Assert.IsTrue(restored.Deck.Single(c => c.InstanceId == card.InstanceId).Upgraded);
            Assert.AreEqual(1, restored.Deck.Count(c => c.Upgraded));
        }

        [Test]
        public void RestSaveAndContinue_PersistResultThenAdvanceNodeOnce()
        {
            var run = RunFlow.NewRun("RUN-REST-STORE", 24, "NEC", 80, StageOneBattleSim.NecStartDeck, new[] { "REL_BLOOD_CHALICE" });
            run.StageIndex = 7;
            run.CurrentHp = 74;
            var result = new RestScreenResult { NodeId = run.CurrentNodeId, Healed = true, HpBefore = 50, HpAfter = 74, MaxHp = run.MaxHp };
            var store = new SaveFileStore("save", new MemorySaveFileSystem());

            Assert.IsTrue(store.SaveRestResult(run, result));
            Assert.AreEqual(RunSavePhase.RestPending, store.LoadRun().Phase);
            Assert.IsTrue(store.ContinueRestAndPersist(store.LoadRun()));
            var next = store.LoadRun();
            var restored = RunSave.Restore(next);
            Assert.AreEqual(RunSavePhase.Map, next.Phase);
            Assert.AreEqual("F1-N9", restored.CurrentNodeId);
            Assert.AreEqual(1, restored.VisitedNodeIds.Count(id => id == "F1-N8"));
            Assert.AreEqual(result.HpAfter, restored.CurrentHp);
        }

        static string VersionOneSaveJson(long seed) =>
            "{\"SaveVersion\":1,\"RunId\":\"RUN-V1\",\"TutorialEnabled\":false,\"TutorialCompleted\":false,\"Phase\":\"Map\",\"Reward\":null,\"Player\":{\"CurrentHp\":80,\"MaxHp\":80},\"Deck\":[{\"InstanceId\":1,\"CardId\":\"NEC_MON_001\",\"UpgradeLevel\":0,\"FromFusion\":false}],\"NextCardInstanceId\":2,\"Map\":{\"CurrentNodeId\":\"F1-N1\",\"VisitedNodeIds\":[],\"NodeEventIds\":{}},\"Relics\":[],\"RngSeed\":" + seed + ",\"StartClass\":\"NEC\",\"Floor\":1,\"StageIndex\":0,\"Gold\":0,\"FusionCharge\":0}";

        [Test]
        public void Restore_RejectsReusedInstanceIdAndBadPosition()
        {
            var save = RunSave.Capture(Floor2BossEntry(), RunSavePhase.Map);
            save.NextCardInstanceId = save.Deck.Max(c => c.InstanceId);
            Assert.Throws<InvalidOperationException>(() => RunSave.Restore(save));

            save = RunSave.Capture(Floor2BossEntry(), RunSavePhase.Map);
            save.Deck[1].InstanceId = save.Deck[0].InstanceId;
            Assert.Throws<InvalidOperationException>(() => RunSave.Restore(save));

            save = RunSave.Capture(Floor2BossEntry(), RunSavePhase.Map);
            save.Floor = 0;
            Assert.Throws<InvalidOperationException>(() => RunSave.Restore(save));

            save = RunSave.Capture(Floor2BossEntry(), RunSavePhase.Map);
            save.StageIndex = 9;
            Assert.Throws<InvalidOperationException>(() => RunSave.Restore(save));

            save = RunSave.Capture(Floor2BossEntry(), RunSavePhase.Map);
            save.SaveVersion = 99;
            Assert.Throws<InvalidOperationException>(() => RunSave.Restore(save));
        }

        [Test]
        public void FiveFloorMapSave_RoundTripsThroughFileStore()
        {
            var run = RunFlow.NewRun("RUN-5", 7, "NEC", 80, StageOneBattleSim.NecStartDeck,
                new[] { "REL_BLOOD_CHALICE" }, mode: RunMode.FiveFloors);
            for (int i = 0; i < 18; i++) RunFlow.CompleteNode(run);

            var files = new MemorySaveFileSystem();
            var store = new SaveFileStore("save", files);
            Assert.IsTrue(store.SaveRun(RunSave.Capture(run, RunSavePhase.Map)));
            var saved = store.LoadRun();
            Assert.AreEqual(2, saved.SaveVersion);
            var restored = RunSave.Restore(saved);
            Assert.AreEqual((RunMode.FiveFloors, 5, false), (restored.Mode, restored.LastFloor, restored.Stage1Build));
            Assert.AreEqual(("F3-N1", 18, 3), (restored.CurrentNodeId, restored.VisitedNodeIds.Count, restored.FusionCharge));

            for (int i = 0; i < 27; i++) RunFlow.CompleteNode(restored);
            Assert.AreEqual(("F5-N9", RunOutcome.Victory, 45),
                (restored.CurrentNodeId, restored.Outcome, restored.VisitedNodeIds.Count));
        }

        [TestCase(1, 3)]
        [TestCase(2, 6)]
        public void RunSlot_CannotRestoreFloorBeyondItsMode(int version, int invalidFloor)
        {
            var run = RunFlow.NewRun("RUN-5", 7, "NEC", 80,
                StageOneBattleSim.NecStartDeck, Array.Empty<string>(), mode: RunMode.FiveFloors);
            for (int i = 0; i < 18; i++) RunFlow.CompleteNode(run);
            var save = RunSave.Capture(run, RunSavePhase.Map);
            save.SaveVersion = version;
            save.Floor = invalidFloor;
            save.Map.CurrentNodeId = RunState.NodeId(invalidFloor, 1);
            Assert.Throws<InvalidOperationException>(() => RunSave.Restore(save));
        }

        [Test]
        public void LegacyV1Slot_RestoresTwoFloorsAndWritesV1Again()
        {
            var files = new MemorySaveFileSystem();
            var store = new SaveFileStore("save", files);
            files.WriteAllText(System.IO.Path.Combine("save", "save_slot_0.json"), VersionOneSaveJson(7));
            var restored = RunSave.Restore(store.LoadRun());
            Assert.AreEqual((RunMode.TwoFloors, 2, true), (restored.Mode, restored.LastFloor, restored.Stage1Build));
            var save = RunSave.Capture(restored, RunSavePhase.Map);
            Assert.IsTrue(store.SaveRun(save));
            Assert.AreEqual(1, store.LoadRun().SaveVersion);
        }

        [Test]
        public void SaveJson_RejectsCorruptJsonAndUnknownVersion()
        {
            Assert.Throws<FormatException>(() => SaveJson.Read("{broken"));
            string json = VersionOneSaveJson(7).Replace("\"SaveVersion\":1", "\"SaveVersion\":99");
            Assert.Throws<InvalidOperationException>(() => RunSave.Restore(SaveJson.Read(json)));
            string exponentSeed = VersionOneSaveJson(7).Replace("\"RngSeed\":7", "\"RngSeed\":7e0");
            Assert.Throws<InvalidOperationException>(() => RunSave.Restore(SaveJson.Read(exponentSeed)));
        }

        [Test]
        public void SaveFileStore_PreservesUnsupportedRunVersion()
        {
            string directory = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "IMP046-" + System.Guid.NewGuid().ToString("N"));
            System.IO.Directory.CreateDirectory(directory);
            string path = System.IO.Path.Combine(directory, SaveFileStore.RunFileName);
            try
            {
                byte[] original = System.Text.Encoding.UTF8.GetBytes("{\"SaveVersion\":99}\r\n");
                System.IO.File.WriteAllBytes(path, original);
                var store = new SaveFileStore(directory);

                var error = Assert.Throws<UnsupportedRunSaveVersionException>(() => store.LoadRun());
                Assert.AreEqual(99, error.Version);
                Assert.IsTrue(System.IO.File.Exists(path));
                CollectionAssert.AreEqual(original, System.IO.File.ReadAllBytes(path));
            }
            finally
            {
                System.IO.File.Delete(path);
                System.IO.Directory.Delete(directory);
            }
        }

        [Test]
        public void MetaSaveJson_MigratesLowerVersionAndRejectsHigherVersion()
        {
            var migrated = MetaSaveJson.Read("{\"SaveVersion\":0,\"MetaSoul\":5,\"UnlockedClasses\":[\"NEC\"]}");
            Assert.AreEqual(1, migrated.SaveVersion);
            Assert.AreEqual(5, migrated.MetaSoul);
            CollectionAssert.AreEqual(new[] { "NEC" }, migrated.UnlockedClasses);
            Assert.Throws<InvalidOperationException>(() => MetaSaveJson.Read("{\"SaveVersion\":2}"));
        }

        [Test]
        public void SaveFileStore_ReplaceFailurePreservesPreviousValidSlot()
        {
            var files = new MemorySaveFileSystem();
            var store = new SaveFileStore("save", files);
            var first = RunSave.Capture(RunFlow.NewRun("RUN-OLD", 3, "NEC", 80, StageOneBattleSim.NecStartDeck, new[] { "REL_BLOOD_CHALICE" }), RunSavePhase.Map);
            Assert.IsTrue(store.SaveRun(first));
            var oldJson = files.ReadAllText(System.IO.Path.Combine("save", "save_slot_0.json"));
            files.FailReplace = true;
            first.Gold = 27;

            Assert.IsFalse(store.SaveRun(first));
            Assert.AreEqual(oldJson, files.ReadAllText(System.IO.Path.Combine("save", "save_slot_0.json")));
            Assert.AreEqual("RUN-OLD", store.LoadRun().RunId);
        }

        [Test]
        public void RewardPending_RoundTripsCandidatesAndPreventsDuplicateConfirmation()
        {
            var run = RunFlow.NewRun("RUN-REWARD", 9, "NEC", 80, StageOneBattleSim.NecStartDeck, new[] { "REL_BLOOD_CHALICE" });
            var pending = new PendingReward { NodeId = run.CurrentNodeId, Source = RewardSource.Battle, Gold = 12, CardChoices = { "NEC_MON_004", "NEC_MON_006" } };
            var save = SaveJson.Read(SaveJson.Write(RunSave.CaptureRewardPending(run, pending, selectedCard: 1)));
            var restored = RunSave.Restore(save);
            var reward = RunSave.RestoreReward(save.Reward);

            Assert.AreEqual(RunSavePhase.RewardPending, save.Phase);
            Assert.AreEqual(1, save.Reward.SelectedCard);
            Assert.IsTrue(RewardFlow.Confirm(restored, reward, save.Reward.SelectedCard, null));
            Assert.IsFalse(RewardFlow.Confirm(restored, reward, save.Reward.SelectedCard, null));
            Assert.AreEqual(12, restored.Gold);
            Assert.AreEqual(11, restored.Deck.Count);
        }

#if UNITY_EDITOR
        [Test]
        public void FirstBuildScene_ContainsAnEnabledRunScreenController_AndNoLegacyRunMapView()
        {
            var entry = System.Array.Find(UnityEditor.EditorBuildSettings.scenes, scene => scene.enabled);
            Assert.NotNull(entry);
            var scene = UnityEditor.SceneManagement.EditorSceneManager.OpenPreviewScene(entry.path);
            try
            {
                Assert.IsTrue(scene.GetRootGameObjects().Any(root =>
                    root.GetComponentsInChildren<UnityEngine.MonoBehaviour>().Any(view =>
                        view != null && view.enabled && view.GetType().FullName == "DarkLegion.UI.RunScreenController")));
                Assert.IsFalse(scene.GetRootGameObjects().Any(root =>
                    root.GetComponentsInChildren<UnityEngine.MonoBehaviour>(true).Any(view =>
                        view != null && view.GetType().FullName == "DarkLegion.UI.RunMapView")));
            }
            finally
            {
                UnityEditor.SceneManagement.EditorSceneManager.ClosePreviewScene(scene);
            }
        }
#endif

        [Test]
        public void RewardConfirmation_RejectsBattleEntryAndStaleRewardAtNextNode()
        {
            var run = RunFlow.NewRun("RUN-REWARD-STALE", 22, "NEC", 80, StageOneBattleSim.NecStartDeck, new[] { "REL_BLOOD_CHALICE" });
            var store = new SaveFileStore("save", new MemorySaveFileSystem());
            var entry = RunSave.Capture(run, RunSavePhase.BattleEntry);
            Assert.IsTrue(store.SaveRun(entry));
            Assert.IsFalse(store.ConfirmRewardAndPersist(store.LoadRun(), null, null));
            Assert.AreEqual("F1-N1", RunSave.Restore(store.LoadRun()).CurrentNodeId);

            var reward = new PendingReward { NodeId = "F1-N1", Source = RewardSource.Battle, Gold = 12 };
            var pending = RunSave.CaptureRewardPending(run, reward);
            Assert.IsTrue(store.SaveRun(pending));
            Assert.AreEqual("F1-N1", RunSave.Restore(store.LoadRun()).CurrentNodeId);
            Assert.IsTrue(store.ConfirmRewardAndPersist(store.LoadRun(), null, null));

            var nextRun = RunSave.Restore(store.LoadRun());
            Assert.AreEqual("F1-N2", nextRun.CurrentNodeId);
            Assert.IsTrue(store.SaveRun(RunSave.Capture(nextRun, RunSavePhase.BattleEntry)));
            Assert.IsFalse(store.ConfirmRewardAndPersist(pending, null, null));
            var resumed = store.LoadRun();
            Assert.AreEqual(RunSavePhase.BattleEntry, resumed.Phase);
            Assert.AreEqual("F1-N2", RunSave.Restore(resumed).CurrentNodeId);
            Assert.AreEqual(12, RunSave.Restore(resumed).Gold);
        }

        [Test]
        public void RewardConfirmation_PersistsPayoutAndNodeAdvanceAsOneRunTransition()
        {
            var run = RunFlow.NewRun("RUN-REWARD-STORE", 22, "NEC", 80, StageOneBattleSim.NecStartDeck, new[] { "REL_BLOOD_CHALICE" });
            var reward = new PendingReward { NodeId = run.CurrentNodeId, Source = RewardSource.Battle, Gold = 12, CardChoices = { "NEC_MON_004" } };
            var pending = RunSave.CaptureRewardPending(run, reward);
            var store = new SaveFileStore("save", new MemorySaveFileSystem());

            Assert.IsTrue(store.SaveRun(pending));
            Assert.IsTrue(store.ConfirmRewardAndPersist(pending, 0, null));
            Assert.IsFalse(store.ConfirmRewardAndPersist(pending, null, null));
            var next = store.LoadRun();
            var restored = RunSave.Restore(next);
            Assert.AreEqual(RunSavePhase.Map, next.Phase);
            Assert.AreEqual("F1-N2", restored.CurrentNodeId);
            Assert.IsTrue(restored.VisitedNodeIds.Contains("F1-N1"));
            Assert.AreEqual(12, restored.Gold);
            Assert.AreEqual(11, restored.Deck.Count);
        }

        [TestCase(RunMode.TwoFloors)]
        [TestCase(RunMode.FiveFloors)]
        public void AshHeart_FloorTwoBossRewardRespectsRunMode(RunMode mode)
        {
            const string relic = "REL_BOSS_2F";
            var data = StageOneBattleSim.Loaded();
            var run = RunFlow.NewRun("ASH-HEART", 7, "NEC", 80,
                new[] { "NEC_MON_001", "NEC_MON_001", "HOL_SKL_004" }, Array.Empty<string>(), mode: mode);
            for (int i = 0; i < 17; i++) RunFlow.CompleteNode(run);
            Assert.AreEqual("F2-N9", run.CurrentNodeId);
            var reward = RewardFlow.ForBattle(run, NodeKind.Boss, data);
            Assert.AreEqual(relic, reward.AutoRelic);
            var pending = RunSave.CaptureRewardPending(run, reward);
            var store = new SaveFileStore("save", new MemorySaveFileSystem());
            Assert.IsTrue(store.SaveRun(pending));

            bool endsRun = mode == RunMode.TwoFloors;
            var settlement = endsRun ? new SettlementPendingDTO
            {
                RunId = run.RunId, Outcome = RunOutcome.Victory, ReachedFloor = 2, ReachedStageIndex = 8
            } : null;
            Assert.IsTrue(store.ConfirmRewardAndPersist(pending, null, null, settlement));
            var committed = store.LoadRun();
            var restored = RunSave.Restore(committed);
            CollectionAssert.AreEqual(new[] { relic }, restored.Relics);

            if (endsRun)
            {
                Assert.AreEqual(RunSavePhase.SettlementPending, committed.Phase);
                Assert.AreEqual(RunOutcome.Victory, restored.Outcome);
                Assert.AreEqual("F2-N9", restored.CurrentNodeId);
                CollectionAssert.Contains(Stage1Scope.DisplayOnlyRelics, relic);
                CollectionAssert.DoesNotContain(Stage1Scope.Relics, relic);
                return;
            }

            Assert.AreEqual(RunSavePhase.Map, committed.Phase);
            Assert.AreEqual("F3-N1", restored.CurrentNodeId);
            var battle = RunBattle.Start(restored, data);
            battle.StartPlayerTurn();
            var firstCard = battle.Player.Deck.Hand.First(card => card.CardId == "NEC_MON_001");
            Assert.AreEqual(PlayResult.Ok, battle.PlayCard(firstCard, null, SlotPosition.Front));
            battle.Queue.Process();
            var first = (RuntimeMonster)battle.Field.At(TeamType.Player, SlotPosition.Front);
            Assert.AreEqual(0, first.Statuses.Stacks(StatusType.Burn));
            Assert.AreEqual(3, battle.EffectiveAttack(first));

            battle.EndTurn();
            battle.StartPlayerTurn();
            Assert.AreEqual(1, first.Statuses.Stacks(StatusType.Burn));
            Assert.AreEqual(5, battle.EffectiveAttack(first));
            Assert.AreEqual(0, battle.Player.Statuses.Stacks(StatusType.Burn));
            Assert.That(battle.Enemies.All(e => e.Statuses.Stacks(StatusType.Burn) == 0));

            var lateCard = battle.Player.Deck.Hand.Single(card => card.CardId == "NEC_MON_001");
            Assert.AreEqual(PlayResult.Ok, battle.PlayCard(lateCard, null, SlotPosition.Middle));
            battle.Queue.Process();
            var late = (RuntimeMonster)battle.Field.At(TeamType.Player, SlotPosition.Middle);
            Assert.AreEqual(0, late.Statuses.Stacks(StatusType.Burn));
            Assert.AreEqual(3, battle.EffectiveAttack(late));

            battle.Queue.EnqueueMain(new DamageAction { Target = first, BaseDamage = 99, IsStatusTick = true });
            battle.Queue.Process();
            Assert.IsTrue(first.IsDead);
            var prayer = battle.Player.Deck.Hand.Single(card => card.CardId == "HOL_SKL_004");
            // IMP-024B: 부활은 사망 개체를 되살리지 않고 같은 카드의 새 개체를 놓는다 (RD08-Z03). 부활 대상은 카드로 고른다 (RD08-V02).
            Assert.AreEqual(PlayResult.Ok, battle.PlayCard(new CardPlay { Card = prayer, ReviveTargets = new[] { first.SourceCard } }));
            battle.Queue.Process();
            Assert.IsTrue(first.IsDead);
            var revivedFirst = battle.Allies.Single(a => !a.IsDead && ReferenceEquals(a.SourceCard, first.SourceCard));
            Assert.AreEqual(0, revivedFirst.Statuses.Stacks(StatusType.Burn));
            // IMP-024B: 부활 개체는 새 개체라 이전 개체가 받은 이번 턴 시작 보너스를 잇지 않는다 (RD08-Z03·Z04, 기존 5).
            // 다음 턴 시작에는 살아 있는 아군으로 다시 받는다 (아래 5). 유물 코드는 바꾸지 않았다.
            Assert.AreEqual(3, battle.EffectiveAttack(revivedFirst));

            battle.EndTurn();
            Assert.AreEqual(3, battle.EffectiveAttack(revivedFirst));
            Assert.AreEqual(3, battle.EffectiveAttack(late));
            battle.StartPlayerTurn();
            Assert.AreEqual(1, revivedFirst.Statuses.Stacks(StatusType.Burn));
            Assert.AreEqual(1, late.Statuses.Stacks(StatusType.Burn));
            Assert.AreEqual(5, battle.EffectiveAttack(revivedFirst));
            Assert.AreEqual(5, battle.EffectiveAttack(late));
        }

        [Test]
        public void RewardConfirmation_WriteFailureLeavesPendingRewardForSafeRetry()
        {
            var run = RunFlow.NewRun("RUN-REWARD-FAIL", 23, "NEC", 80, StageOneBattleSim.NecStartDeck, new[] { "REL_BLOOD_CHALICE" });
            var pending = RunSave.CaptureRewardPending(run, new PendingReward { NodeId = run.CurrentNodeId, Source = RewardSource.Battle, Gold = 7 });
            var files = new MemorySaveFileSystem();
            var store = new SaveFileStore("save", files);
            Assert.IsTrue(store.SaveRun(pending));
            string committed = files.ReadAllText(System.IO.Path.Combine("save", "save_slot_0.json"));
            files.FailReplace = true;

            Assert.IsFalse(store.ConfirmRewardAndPersist(pending, null, null));
            Assert.AreEqual(committed, files.ReadAllText(System.IO.Path.Combine("save", "save_slot_0.json")));
            Assert.AreEqual(RunSavePhase.RewardPending, store.LoadRun().Phase);
        }

        [Test]
        public void SettlementPending_RoundTripsAndMetaPayoutIsIdempotent()
        {
            var run = RunFlow.NewRun("RUN-SETTLE", 10, "NEC", 80, StageOneBattleSim.NecStartDeck, new[] { "REL_BLOOD_CHALICE" });
            RunLifecycle.Forfeit(run);
            var settlement = new SettlementPendingDTO { RunId = run.RunId, Outcome = run.Outcome, ReachedFloor = 1, ReachedStageIndex = 3, MetaSoul = 9, Stats = new MetaStatsDTO { TotalFusion = 2, FloorClearCount = new[] { 1, 0, 0, 0, 0 } }, NewAchievements = { "ACH_TEST" } };
            var save = SaveJson.Read(SaveJson.Write(RunSave.CaptureSettlement(run, settlement)));
            Assert.AreEqual(RunOutcome.Forfeit, RunSave.Restore(save).Outcome);
            var files = new MemorySaveFileSystem();
            var store = new SaveFileStore("save", files);

            Assert.IsTrue(store.ApplySettlement(save.Settlement));
            Assert.IsTrue(store.ApplySettlement(save.Settlement));
            var meta = store.LoadMeta();
            Assert.AreEqual(9, meta.MetaSoul);
            Assert.AreEqual(2, meta.Stats.TotalFusion);
            Assert.AreEqual(1, meta.Stats.FloorClearCount[0]);
            Assert.IsTrue(meta.AchievementFlags["ACH_TEST"]);
            Assert.AreEqual("RUN-SETTLE", meta.LastSettledRunId);
        }

        [Test]
        public void TutorialCompletion_ReconcilesMetaOnceFromSavedRun()
        {
            var run = RunFlow.NewRun("RUN-TUTORIAL-SAVE", 26, "NEC", 80, StageOneBattleSim.NecStartDeck, new[] { "REL_BLOOD_CHALICE" }, tutorialEnabled: true);
            run.TutorialCompleted = true;
            var save = RunSave.Capture(run, RunSavePhase.Map);
            var store = new SaveFileStore("save", new MemorySaveFileSystem());

            Assert.IsTrue(store.SaveRun(save));
            Assert.IsTrue(store.LoadRun().TutorialCompleted);
            Assert.IsTrue(store.LoadRun().TutorialCompleted);
            Assert.IsTrue(store.LoadMeta().TutorialDone);
        }

        [Test]
        public void EventResult_RoundTripsAppliedOutcomeAndContinuesOnce()
        {
            var run = RunFlow.NewRun("RUN-EVENT", 11, "NEC", 80, StageOneBattleSim.NecStartDeck, new[] { "REL_BLOOD_CHALICE" });
            run.StageIndex = 2;
            run.CurrentHp = 75;
            var pending = new EventPendingDTO
            {
                NodeId = "F1-N3",
                EventId = "EVT_FORGOTTEN_SHRINE",
                Phase = EventScreenPhase.Result,
                Outcome = new EventOutcome { NodeId = "F1-N3", EventId = "EVT_FORGOTTEN_SHRINE", Option = 1, HpDelta = 15, Confirmed = true },
                Choice = new EventChoice(),
                Result = new EventScreenResult { NodeId = "F1-N3", EventId = "EVT_FORGOTTEN_SHRINE", Option = 1, HpBefore = 60, HpAfter = 75, MaxHpBefore = 80, MaxHpAfter = 80, RunOutcome = RunOutcome.InProgress }
            };
            var store = new SaveFileStore("save", new MemorySaveFileSystem());
            Assert.IsTrue(store.SaveEventResult(run, pending));
            var save = SaveJson.Read(SaveJson.Write(store.LoadRun()));
            var restoredRun = RunSave.Restore(save);
            Assert.AreEqual(EventScreenPhase.Result, save.Reward.Event.Phase);
            Assert.AreEqual(75, save.Reward.Event.Result.HpAfter);
            Assert.AreEqual(75, restoredRun.CurrentHp);
            Assert.IsTrue(store.ContinueEventAndPersist(save));
            Assert.IsFalse(store.ContinueEventAndPersist(save));
            var after = RunSave.Restore(store.LoadRun());
            Assert.AreEqual("F1-N4", after.CurrentNodeId);
            Assert.AreEqual(1, after.VisitedNodeIds.Count(id => id == "F1-N3"));
        }

        [Test]
        public void EventPicking_RoundTripsPendingDtoLosslessly()
        {
            var run = RunFlow.NewRun("RUN-EVENT-PICK", 12, "NEC", 80, StageOneBattleSim.NecStartDeck, new[] { "REL_BLOOD_CHALICE" });
            run.StageIndex = 2;
            run.Gold = 9;
            var pending = new EventPendingDTO
            {
                NodeId = "F1-N3",
                EventId = "EVT_WANDER_MERCHANT",
                Phase = EventScreenPhase.Picking,
                Outcome = new EventOutcome { NodeId = "F1-N3", EventId = "EVT_WANDER_MERCHANT", Option = 1, GoldDelta = -8, CardChoices = { "NEC_MON_001", "NEC_MON_002", "NEC_SKL_003" }, CardChooseOne = true },
                Choice = new EventChoice { CardIndex = 1 }
            };
            string json = SaveJson.Write(RunSave.CaptureEventPending(run, pending));
            var save = SaveJson.Read(json);
            Assert.AreEqual(json, SaveJson.Write(save));
            Assert.AreEqual(EventScreenPhase.Picking, save.Reward.Event.Phase);
            Assert.AreEqual(1, save.Reward.Event.Choice.CardIndex);
            Assert.AreEqual(9, RunSave.Restore(save).Gold);
        }

        [Test]
        public void ForcedEventBattleEntry_RestoresEventDecisionAndAlreadyAppliedRunState()
        {
            var run = RunFlow.NewRun("RUN-FORCED", 13, "NEC", 80, StageOneBattleSim.NecStartDeck, new[] { "REL_BLOOD_CHALICE" });
            run.StageIndex = 2;
            run.CurrentHp = 68;
            run.NodeEventIds[run.CurrentNodeId] = "EVT_SOUL_PRISON";
            var pending = new EventPendingDTO { NodeId = run.CurrentNodeId, EventId = "EVT_SOUL_PRISON", Phase = EventScreenPhase.Result,
                Outcome = new EventOutcome { NodeId = run.CurrentNodeId, EventId = "EVT_SOUL_PRISON", Option = 1, HpDelta = -12, ForcedBattle = true, Confirmed = true },
                Choice = new EventChoice(), Result = new EventScreenResult { NodeId = run.CurrentNodeId, EventId = "EVT_SOUL_PRISON", Option = 1, HpBefore = 80, HpAfter = 68, MaxHpBefore = 80, MaxHpAfter = 80, ForcedBattle = true, RunOutcome = RunOutcome.InProgress } };
            var save = SaveJson.Read(SaveJson.Write(RunSave.CaptureForcedBattleEntry(run, pending)));
            var restored = RunSave.Restore(save);

            Assert.AreEqual(RunSavePhase.BattleEntry, save.Phase);
            Assert.AreEqual(68, restored.CurrentHp);
            Assert.IsTrue(save.BattleEntryEvent.Outcome.ForcedBattle);
            Assert.AreEqual(-12, save.BattleEntryEvent.Outcome.HpDelta);
            Assert.AreEqual(68, save.BattleEntryEvent.Result.HpAfter);
        }

        [Test]
        public void EventStore_ContinueAtomicallyPersistsForcedBattleEntry()
        {
            var run = RunFlow.NewRun("RUN-FORCED-STORE", 25, "NEC", 80, StageOneBattleSim.NecStartDeck, new[] { "REL_BLOOD_CHALICE" });
            run.StageIndex = 2;
            run.NodeEventIds[run.CurrentNodeId] = "EVT_SOUL_PRISON";
            var pending = new EventPendingDTO { NodeId = run.CurrentNodeId, EventId = "EVT_SOUL_PRISON", Phase = EventScreenPhase.Result,
                Outcome = new EventOutcome { NodeId = run.CurrentNodeId, EventId = "EVT_SOUL_PRISON", Option = 1, ForcedBattle = true, Confirmed = true },
                Choice = new EventChoice(), Result = new EventScreenResult { NodeId = run.CurrentNodeId, EventId = "EVT_SOUL_PRISON", Option = 1, Text = "전투", HpBefore = 80, HpAfter = 80, MaxHpBefore = 80, MaxHpAfter = 80, ForcedBattle = true, RunOutcome = RunOutcome.InProgress } };
            var store = new SaveFileStore("save", new MemorySaveFileSystem());

            Assert.IsTrue(store.SaveEventResult(run, pending));
            Assert.IsTrue(store.ContinueEventAndPersist(store.LoadRun()));
            var save = store.LoadRun();
            Assert.AreEqual(RunSavePhase.BattleEntry, save.Phase);
            Assert.IsTrue(save.BattleEntryEvent.Outcome.ForcedBattle);
            Assert.AreEqual("F1-N3", RunSave.Restore(save).CurrentNodeId);
        }

        [Test]
        public void DeleteSettledRun_PreservesSlotUntilMetaPayoutIsCommitted()
        {
            var store = new SaveFileStore("save", new MemorySaveFileSystem());
            Assert.IsFalse(store.HasRunSlot);
            var run = Floor2BossEntry();
            RunLifecycle.Forfeit(run);
            var settlement = new SettlementPendingDTO { RunId = run.RunId, Outcome = run.Outcome };
            Assert.IsTrue(store.SaveRun(RunSave.CaptureSettlement(run, settlement)));
            Assert.Throws<InvalidOperationException>(() => store.DeleteSettledRun());
            Assert.IsTrue(store.HasRunSlot);

            Assert.IsTrue(store.ApplySettlement(settlement));
            store.DeleteSettledRun();
            Assert.IsFalse(store.HasRunSlot);
            Assert.AreEqual(run.RunId, store.LoadMeta().LastSettledRunId);
        }

        [Test]
        public void ReplaceActiveRun_PreservesSlotOnFailureAndRejectsRepeatedConfirmation()
        {
            var files = new MemorySaveFileSystem();
            var store = new SaveFileStore("save", files);
            var previous = RunSave.Capture(Floor2BossEntry(), RunSavePhase.Map);
            var newRun = RunFlow.NewRun("NEW-RUN", 99, "NEC", 80, StageOneBattleSim.NecStartDeck, Array.Empty<string>());
            var next = RunSave.Capture(newRun, RunSavePhase.Map);
            Assert.IsTrue(store.SaveRun(previous));
            Assert.IsTrue(store.SaveMeta(new MetaSaveDTO { MetaSoul = 17 }));
            files.FailReplace = true;

            Assert.IsFalse(store.ReplaceActiveRun(previous, next));
            Assert.AreEqual(previous.RunId, store.LoadRun().RunId);
            files.FailReplace = false;
            Assert.IsTrue(store.ReplaceActiveRun(previous, next));
            Assert.IsFalse(store.ReplaceActiveRun(previous, next));
            Assert.AreEqual(next.RunId, store.LoadRun().RunId);
            Assert.AreEqual(17, store.LoadMeta().MetaSoul);
            Assert.IsNull(store.LoadMeta().LastSettledRunId);
        }

        private sealed class MemorySaveFileSystem : ISaveFileSystem
        {
            readonly System.Collections.Generic.Dictionary<string, string> _files = new System.Collections.Generic.Dictionary<string, string>();
            public bool FailReplace;
            public bool FailRead { get; set; }
            public void CreateDirectory(string path) { }
            public bool Exists(string path) => _files.ContainsKey(path);
            public string ReadAllText(string path) => FailRead ? throw new System.IO.IOException("simulated read failure") : _files[path];
            public void WriteAllText(string path, string contents) => _files[path] = contents;
            public void Move(string source, string destination) { _files[destination] = _files[source]; _files.Remove(source); }
            public void Replace(string source, string destination) { if (FailReplace) throw new System.IO.IOException("simulated replace failure"); _files[destination] = _files[source]; _files.Remove(source); }
            public void Delete(string path) => _files.Remove(path);
            public string[] GetFiles(string path, string pattern) => _files.Keys.Where(k => k.EndsWith(".tmp", StringComparison.Ordinal)).ToArray();
        }

        private static RunState Floor2BossEntry()
        {
            var run = RunFlow.NewRun("RUN-PROG07", 7, "NEC", 80, StageOneBattleSim.NecStartDeck, new[] { "REL_BLOOD_CHALICE" }, tutorialEnabled: true);
            run.Floor = 2;
            run.StageIndex = 8;
            run.VisitedNodeIds.Add("F1-N9");
            run.VisitedNodeIds.Add("F2-N8");
            run.NodeEventIds["F2-N3"] = "EVT_DARK_BET";
            run.CurrentHp = 55;
            run.Gold = 17;
            run.FusionCharge = 1;
            run.Deck[0].Upgraded = true;
            run.Deck[1].FromFusion = true;
            return run;
        }

        private static void AssertRun(RunState run)
        {
            Assert.AreEqual("RUN-PROG07", run.RunId);
            Assert.AreEqual(7L, run.RngSeed);
            Assert.AreEqual("NEC", run.StartClass);
            Assert.AreEqual(2, run.Floor);
            Assert.AreEqual(8, run.StageIndex);
            Assert.AreEqual("F2-N9", run.CurrentNodeId);
            Assert.AreEqual(55, run.CurrentHp);
            Assert.AreEqual(80, run.MaxHp);
            Assert.AreEqual(17, run.Gold);
            Assert.AreEqual(1, run.FusionCharge);
            Assert.AreEqual(11, run.NextCardInstanceId);
            Assert.IsTrue(run.TutorialEnabled);
            Assert.IsFalse(run.TutorialCompleted);
            Assert.IsTrue(run.Stage1Build);
            Assert.AreEqual(2, run.LastFloor);
            Assert.AreEqual(RunOutcome.InProgress, run.Outcome);
            CollectionAssert.AreEqual(new[] { "F1-N9", "F2-N8" }, run.VisitedNodeIds);
            Assert.AreEqual("EVT_DARK_BET", run.NodeEventIds["F2-N3"]);
            CollectionAssert.AreEqual(new[] { "REL_BLOOD_CHALICE" }, run.Relics);
            Assert.AreEqual(10, run.Deck.Count);
            Assert.AreEqual(1, run.Deck[0].InstanceId);
            Assert.AreEqual("NEC_MON_001", run.Deck[0].CardId);
            Assert.IsTrue(run.Deck[0].Upgraded);
            Assert.IsFalse(run.Deck[0].FromFusion);
            Assert.AreEqual(2, run.Deck[1].InstanceId);
            Assert.AreEqual("NEC_MON_002", run.Deck[1].CardId);
            Assert.IsFalse(run.Deck[1].Upgraded);
            Assert.IsTrue(run.Deck[1].FromFusion);
        }

        private static OpeningView Opening(RunState run, GameDataLoadResult data)
        {
            var ctx = RunBattle.Start(run, data);
            TurnFlow.StartPlayerTurn(ctx);
            var boss = ctx.Enemies[0];
            var action = ctx.Intents[boss][0];
            return new OpeningView
            {
                Hand = ctx.Player.Deck.Hand.Select(c => c.InstanceId + ":" + c.CardId).ToArray(),
                BossId = boss.DataId,
                ActionId = action.ActionId,
                Intent = ctx.IntentOf(boss)
            };
        }

        private struct OpeningView
        {
            public string[] Hand;
            public string BossId;
            public string ActionId;
            public IntentKind Intent;
        }
    }
}
