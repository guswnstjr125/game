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
        public void Restore_WithoutCatalogMustNotReturnUnvalidatedRun()
        {
            Assert.IsNull(typeof(RunSave).GetMethod("Restore", new[] { typeof(SaveData) }));
            Assert.IsNull(typeof(RunSave).GetMethod("RestoreReward", new[] { typeof(SaveData), typeof(RunState) }));
            var run = RunFlow.NewRun("RUN-BYPASS", 1, "NEC", 80, new[] { "NEC_MON_001" }, Array.Empty<string>());
            Assert.Throws<ArgumentNullException>(() => RunSave.Restore(RunSave.Capture(run, RunSavePhase.Map), null));
        }

        [Test]
        public void Store_WithoutCatalogMustNotPermitUnvalidatedRestore()
        {
            Assert.Throws<ArgumentNullException>(() => new SaveFileStore("isolated-bypass", new MemorySaveFileSystem(), null));
            Assert.IsNull(typeof(SaveFileStore).GetConstructor(new[] { typeof(string) }));
            Assert.IsNull(typeof(SaveFileStore).GetConstructor(new[] { typeof(string), typeof(ISaveFileSystem) }));
        }
        [TestCase("missing-card", false)]
        [TestCase("CUR_UNKNOWN", false)]
        [TestCase("missing-relic", true)]
        public void Restore_RejectsUnknownCatalogIds(string id, bool relic)
        {
            var run = RunFlow.NewRun("RUN-INVALID", 1, "NEC", 80, new[] { "NEC_MON_001", "CUR_001" }, new[] { "REL_BLOOD_CHALICE" });
            var save = RunSave.Capture(run, RunSavePhase.Map);
            if (relic) save.Relics[0].RelicId = id;
            else save.Deck[0].CardId = id;
            Assert.Throws<InvalidOperationException>(() => RunSave.Restore(save, StageOneBattleSim.Loaded()));
        }

        [TestCase("unknown-card", false)]
        [TestCase("CUR_UNKNOWN", false)]
        [TestCase("unknown-relic", true)]
        public void LoadRun_RejectsUnknownContentWithoutChangingSavedFile(string id, bool relic)
        {
            var files = new MemorySaveFileSystem();
            var store = new SaveFileStore("isolated-catalog", files, StageOneBattleSim.Loaded());
            var run = RunFlow.NewRun("RUN-INVALID", 1, "NEC", 80, new[] { "NEC_MON_001", "CUR_001" }, new[] { "REL_BLOOD_CHALICE" });
            var save = RunSave.Capture(run, RunSavePhase.BattleEntry);
            if (relic) save.Relics[0].RelicId = id;
            else save.Deck[0].CardId = id;
            Assert.IsTrue(store.SaveRun(save));
            string path = System.IO.Path.Combine("isolated-catalog", SaveFileStore.RunFileName);
            string original = files.ReadAllText(path);
            Assert.IsNotNull(SaveJson.Read(original), "DTO 역직렬화는 콘텐츠 검증과 별개다");
            var ex = Assert.Throws<InvalidOperationException>(() => store.LoadRun());
            StringAssert.Contains(relic ? "unknown relic id" : "unknown card id", ex.Message);
            Assert.AreEqual(original, files.ReadAllText(path));
            Assert.IsFalse(files.Exists(System.IO.Path.Combine("isolated-catalog", SaveFileStore.MetaFileName)));
        }

        [Test]
        public void Restore_CatalogAllowsKnownCardCurseAndRelic()
        {
            var run = RunFlow.NewRun("RUN-VALID", 1, "NEC", 80, new[] { "NEC_MON_001", "CUR_001" }, new[] { "REL_BLOOD_CHALICE" });
            var restored = RunSave.Restore(RunSave.Capture(run, RunSavePhase.Map), StageOneBattleSim.Loaded());
            CollectionAssert.AreEqual(new[] { "NEC_MON_001", "CUR_001" }, restored.Deck.Select(c => c.CardId));
            CollectionAssert.AreEqual(new[] { "REL_BLOOD_CHALICE" }, restored.Relics);
        }

        [TestCase(3)]
        [TestCase(4)]
        public void Restore_PreservesLegacyStartCrystal(int value)
        {
            var run = RunFlow.NewRun("RUN-CRYSTAL", 1, "NEC", 80, new[] { "NEC_MON_001" }, new[] { "REL_BLOOD_CHALICE" }, mode: RunMode.FiveFloors);
            run.StartCrystal = value;
            var save = SaveJson.Read(SaveJson.Write(RunSave.Capture(run, RunSavePhase.BattleEntry)));
            Assert.AreEqual(value, RunSave.Restore(save, StageOneBattleSim.Loaded()).StartCrystal);
        }

        [Test]
        public void Restore_RecognizesRegisteredRelicPoolUnlockAndRejectsUnknownSnapshotId()
        {
            var data = StageOneBattleSim.Loaded();
            var run = RunFlow.NewRun("RUN-UNLOCK", 1, "NEC", 80, new[] { "NEC_MON_001" }, new[] { "REL_BLOOD_CHALICE" }, mode: RunMode.FiveFloors);
            run.UnlockedRelicsAtStart.Add("UNL_RELIC_BOSS");
            var save = RunSave.Capture(run, RunSavePhase.Map);
            CollectionAssert.AreEqual(new[] { "UNL_RELIC_BOSS" }, RunSave.Restore(save, data).UnlockedRelicsAtStart);
            save.UnlockedRelicsAtStart[0] = "UNL_RELIC_UNKNOWN";
            Assert.Throws<InvalidOperationException>(() => RunSave.Restore(save, data));
        }


        [Test]
        public void Restore_RejectsUnknownPendingRewardBeforeSelection()
        {
            var data = StageOneBattleSim.Loaded();
            var run = RunFlow.NewRun("RUN-REWARD-INVALID", 1, "NEC", 80, new[] { "NEC_MON_001" }, new[] { "REL_BLOOD_CHALICE" });
            var reward = RewardFlow.ForBattle(run, NodeKind.Battle, data);
            var save = RunSave.CaptureRewardPending(run, reward);
            var restored = RunSave.Restore(save, data);
            save.Reward.CardChoices[0] = "unknown-reward-card";
            Assert.Throws<InvalidOperationException>(() => RunSave.Restore(save, data));
            Assert.Throws<InvalidOperationException>(() => RunSave.RestoreReward(save, restored, data));
        }

        [Test]
        public void Emergency_PreservesStoredCheckpointAndMetaForRetry()
        {
            var data = StageOneBattleSim.Loaded();
            var files = new MemorySaveFileSystem();
            var store = new SaveFileStore("emergency-isolated", files, data);
            var meta = MetaSaveDTO.New();
            meta.MetaSoul = 37;
            meta.MetaSigil = 4;
            meta.AchievementFlags["ACH_TEST"] = true;
            meta.UnlockedCards.Add("UNL_CARD_RARE_T1");
            Assert.IsTrue(store.SaveMeta(meta));
            string metaPath = System.IO.Path.Combine("emergency-isolated", SaveFileStore.MetaFileName);
            string beforeMeta = files.ReadAllText(metaPath);
            var map = RunMapSession.NewNecRun(data, 9, false);
            Assert.IsTrue(store.SaveRun(RunSave.Capture(map.Run, RunSavePhase.BattleEntry)));
            string path = System.IO.Path.Combine("emergency-isolated", SaveFileStore.RunFileName);
            string before = files.ReadAllText(path);
            var session = map.EnterBattle();
            session.Context.Player.CurrentHP = 1;
            for (int i = 0; i <= BattleLimits.MaxQueueCount; i++)
                session.Context.Queue.EnqueueMain(new EffectAction(BattleActionType.Trigger, "test", c => { }));
            Assert.AreEqual(BattleOutcome.EmergencyStopped, session.Context.EvaluateOutcome());
            Assert.AreEqual(BattleOutcome.EmergencyStopped, map.Result().Battle);
            Assert.AreEqual(before, files.ReadAllText(path));
            Assert.AreEqual(beforeMeta, files.ReadAllText(metaPath));
            var retry = new RunMapSession(RunSave.Restore(store.LoadRun(), data), data).EnterBattle();
            Assert.AreEqual(80, retry.Context.Player.CurrentHP);
            Assert.AreEqual(BattleOutcome.None, retry.Context.Outcome);
        }
        [Test]
        public void FusionCatalyst_PromotedCardSurvivesResumeAndReceivesBloodSealHp()
        {
            var data = StageOneBattleSim.Loaded();
            var run = RunFlow.NewRun("FUSION-CATALYST", 1, "NEC", 80, new[] { "NEC_MON_002", "NEC_MON_002" },
                new[] { "REL_RARE_002", "REL_BOSS_3F" }, mode: RunMode.FiveFloors);
            for (int i = 0; i < 27; i++) RunFlow.CompleteNode(run);
            var battle = RunBattle.Start(run, data);
            battle.StartPlayerTurn();
            var materials = battle.Player.Deck.Hand.ToArray();
            var fused = battle.Fuse(materials[0], materials[1]);
            Assert.IsTrue(fused.Ok);
            Assert.AreEqual("FUS_001", fused.RecipeId);
            Assert.AreEqual("NEC_MON_015", fused.Result.CardId);
            Assert.IsTrue(fused.Result.FromFusion);

            Assert.AreEqual(BattleOutcome.Victory, battle.EvaluateOutcome(80, 0));
            RunBattle.Finish(run, battle);
            RunFlow.CompleteNode(run);
            var restored = RunSave.Restore(SaveJson.Read(SaveJson.Write(RunSave.Capture(run, RunSavePhase.Map))), StageOneBattleSim.Loaded());
            var saved = restored.Deck.Single();
            Assert.AreEqual("NEC_MON_015", saved.CardId);
            Assert.AreEqual(fused.Result.InstanceId, saved.InstanceId);
            Assert.IsTrue(saved.FromFusion);

            var next = RunBattle.Start(restored, data);
            next.StartPlayerTurn();
            Assert.AreEqual(PlayResult.Ok, next.PlayCard(next.Player.Deck.Hand.Single(), null, SlotPosition.Front));
            next.Queue.Process();
            var summoned = (RuntimeMonster)next.Field.At(TeamType.Player, SlotPosition.Front);
            Assert.AreEqual((33, 33), (summoned.MaxHP.FinalValue, summoned.CurrentHP));
        }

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

            var restored = RunSave.Restore(SaveJson.Read(SaveJson.Write(RunSave.Capture(run, RunSavePhase.Map))), StageOneBattleSim.Loaded());
            var resumed = RunBattle.Start(restored, data);
            var attacker = SummonPair(resumed, sacrifice: false);
            var target = new RuntimeEnemy("CROWN-TARGET", "TEST", 100, 0, 0, false);
            new DamageAction { Source = attacker, Target = target, IsAttack = true, BaseDamage = 3 }.Execute(resumed);
            Assert.AreEqual(97, target.CurrentHP);
            Assert.AreEqual(SacrificeResult.Ok, resumed.Sacrifice(
                (RuntimeMonster)resumed.Field.At(TeamType.Player, SlotPosition.Middle)));
            resumed.Queue.Process();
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
                    Assert.AreEqual(SacrificeResult.Ok, ctx.Sacrifice(
                        (RuntimeMonster)ctx.Field.At(TeamType.Player, SlotPosition.Middle)));
                    ctx.Queue.Process();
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

            var original = RunBattle.Start(run, data);
            Assert.IsFalse(KillSummonedMonster(original).IsDead);
            var replay = RunBattle.Start(RunSave.Restore(SaveJson.Read(checkpoint), StageOneBattleSim.Loaded()), data);
            Assert.IsFalse(KillSummonedMonster(replay).IsDead);

            Assert.AreEqual(BattleOutcome.Victory, original.EvaluateOutcome(80, 0));
            RunBattle.Finish(run, original);
            var pending = RunSave.CaptureRewardPending(run, RewardFlow.ForBattle(run, NodeKind.Battle, data));
            var store = new SaveFileStore("save", new MemorySaveFileSystem(), StageOneBattleSim.Loaded());
            Assert.IsTrue(store.SaveRun(pending));
            Assert.IsTrue(store.ConfirmRewardAndPersist(pending, null, null));
            var restored = RunSave.Restore(store.LoadRun(), StageOneBattleSim.Loaded());
            Assert.AreEqual("F4-N2", restored.CurrentNodeId);
            Assert.IsTrue(restored.RelicUsedThisRun["REL_RARE_001"]);
            Assert.IsTrue(KillSummonedMonster(RunBattle.Start(restored, data)).IsDead);

            RuntimeMonster KillSummonedMonster(BattleContext battle)
            {
                battle.StartPlayerTurn();
                Assert.AreEqual(PlayResult.Ok, battle.PlayCard(battle.Player.Deck.Hand.Single(), null, SlotPosition.Front));
                battle.Queue.Process();
                var ally = (RuntimeMonster)battle.Field.At(TeamType.Player, SlotPosition.Front);
                battle.Queue.EnqueueMain(new DamageAction { Target = ally, BaseDamage = 99, IsStatusTick = true });
                battle.Queue.Process();
                return ally;
            }
        }

        [Test]
        public void BloodSeal_FusionResultKeepsItsOriginAcrossBattlesAndSave()
        {
            var data = StageOneBattleSim.Loaded();
            var run = RunFlow.NewRun("BLOOD-SEAL", 7, "NEC", 80, new[] { "NEC_MON_002", "NEC_MON_002" },
                new[] { "REL_BOSS_3F" }, mode: RunMode.FiveFloors);
            for (int i = 0; i < 27; i++) RunFlow.CompleteNode(run);
            Assert.AreEqual("F4-N1", run.CurrentNodeId);
            var battle = RunBattle.Start(run, data);
            battle.StartPlayerTurn();
            var materials = battle.Player.Deck.Hand.ToArray();
            var fusion = battle.Fuse(materials[0], materials[1]);
            Assert.IsTrue(fusion.Ok);
            Assert.AreEqual("NEC_MON_013", fusion.Result.CardId);
            battle.Player.CurrentCrystal = 3;
            Assert.AreEqual(PlayResult.Ok, battle.PlayCard(fusion.Result, null, SlotPosition.Front));
            battle.Queue.Process();
            var original = (RuntimeMonster)battle.Field.At(TeamType.Player, SlotPosition.Front);
            Assert.AreEqual((23, 23), (original.MaxHP.FinalValue, original.CurrentHP));

            Assert.AreEqual(BattleOutcome.Victory, battle.EvaluateOutcome(80, 0));
            RunBattle.Finish(run, battle);
            var pending = RunSave.CaptureRewardPending(run, RewardFlow.ForBattle(run, NodeKind.Battle, data));
            var store = new SaveFileStore("save", new MemorySaveFileSystem(), StageOneBattleSim.Loaded());
            Assert.IsTrue(store.SaveRun(pending));
            Assert.IsTrue(store.ConfirmRewardAndPersist(pending, null, null));
            var restored = RunSave.Restore(store.LoadRun(), StageOneBattleSim.Loaded());
            Assert.AreEqual("F4-N2", restored.CurrentNodeId);
            var saved = restored.Deck.Single();
            Assert.AreEqual(fusion.Result.InstanceId, saved.InstanceId);
            Assert.IsTrue(saved.FromFusion);

            var resumed = RunBattle.Start(restored, data);
            resumed.StartPlayerTurn();
            var card = resumed.Player.Deck.Hand.Single();
            Assert.IsTrue(card.FromFusion);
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
        public void F5Curse_DistinctExecutionsPersistOnlyAfterBattleSettlement()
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

            var restarted = RunBattle.Start(RunSave.Restore(SaveJson.Read(checkpoint), StageOneBattleSim.Loaded()), data);
            CollectionAssert.AreEqual(new[] { existing.InstanceId },
                restarted.Player.Deck.DrawPile.Where(c => c.CardId == "CUR_001").Select(c => c.InstanceId));
            Assert.AreEqual(1, run.Deck.Count(c => c.CardId == "CUR_001"));

            Assert.AreEqual(BattleOutcome.Victory, battle.EvaluateOutcome(battle.Player.CurrentHP, 0));
            RunBattle.Finish(run, battle);
            RunBattle.Finish(run, battle); // 같은 저주 인스턴스의 정산은 중복되지 않는다.
            var saved = RunSave.Restore(SaveJson.Read(SaveJson.Write(RunSave.Capture(run, RunSavePhase.Map))), StageOneBattleSim.Loaded());
            CollectionAssert.AreEquivalent(added.Select(c => c.InstanceId).Append(existing.InstanceId),
                saved.Deck.Where(c => c.CardId == "CUR_001").Select(c => c.InstanceId));
            Assert.Greater(saved.NextCardInstanceId, added.Max(c => c.InstanceId));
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

            var fromMap = RunSave.Restore(map, StageOneBattleSim.Loaded());
            var fromBattle = RunSave.Restore(battle, StageOneBattleSim.Loaded());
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
            var resumed = RunBattle.Start(RunSave.Restore(SaveJson.Read(checkpoint), StageOneBattleSim.Loaded()), data);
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
            var restored = RunSave.Restore(SaveJson.Read(json), StageOneBattleSim.Loaded());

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

            var restored = RunSave.Restore(SaveJson.Read(SaveJson.Write(RunSave.Capture(run, RunSavePhase.Map))), StageOneBattleSim.Loaded());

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
            var run = RunSave.Restore(SaveJson.Read(VersionOneSaveJson(7)), StageOneBattleSim.Loaded());

            Assert.AreEqual(7L, run.RngSeed);
            Assert.AreEqual("F1-N1", run.CurrentNodeId);
        }

        [Test]
        public void RestPending_RestoresAppliedHealingWithoutApplyingItAgainAndCompletesOnce()
        {
            var data = StageOneBattleSim.Loaded();
            var run = RunFlow.NewRun("RUN-REST", 19, "NEC", 80, StageOneBattleSim.NecStartDeck, new[] { "REL_BLOOD_CHALICE" });
            run.StageIndex = 7;
            run.CurrentHp = 50;
            int before = run.CurrentHp;
            Assert.IsTrue(RestFlow.Heal(run, data));
            var result = new RestScreenResult { NodeId = run.CurrentNodeId, Healed = true, HpBefore = before, HpAfter = run.CurrentHp, MaxHp = run.MaxHp };
            var saved = SaveJson.Read(SaveJson.Write(RunSave.CaptureRest(run, result)));
            var restored = RunSave.Restore(saved, StageOneBattleSim.Loaded());
            int restoredHp = restored.CurrentHp;
            int completions = 0;
            var session = RestScreenSession.RestorePending(restored, data, saved.Rest, _ => { completions++; RunFlow.CompleteNode(restored); });

            Assert.AreEqual(RestScreenPhase.Result, session.Phase);
            Assert.AreEqual(restoredHp, restored.CurrentHp);
            Assert.IsTrue(session.Continue());
            Assert.IsFalse(session.Continue());
            Assert.AreEqual(restoredHp, restored.CurrentHp);
            Assert.AreEqual(1, completions);
            Assert.AreEqual(1, restored.VisitedNodeIds.Count(id => id == "F1-N8"));
            Assert.AreEqual(8, restored.StageIndex);
        }

        [Test]
        public void RestPending_RestoresAppliedUpgradeWithoutUpgradingAnotherTime()
        {
            var data = StageOneBattleSim.Loaded();
            var run = RunFlow.NewRun("RUN-REST-UPGRADE", 20, "NEC", 80, StageOneBattleSim.NecStartDeck, new[] { "REL_BLOOD_CHALICE" });
            run.StageIndex = 7;
            var card = run.Deck.First(c => RunDeckRules.IsUpgradable(c, data.Cards));
            Assert.IsTrue(RestFlow.Upgrade(run, data, card.InstanceId));
            var result = new RestScreenResult { NodeId = run.CurrentNodeId, Upgraded = true, HpBefore = run.CurrentHp, HpAfter = run.CurrentHp, MaxHp = run.MaxHp, UpgradedInstanceId = card.InstanceId, UpgradedCardId = card.CardId };
            var save = SaveJson.Read(SaveJson.Write(RunSave.CaptureRest(run, result)));
            var restored = RunSave.Restore(save, StageOneBattleSim.Loaded());
            var before = restored.Deck.Select(c => c.Upgraded).ToArray();
            int complete = 0;
            var session = RestScreenSession.RestorePending(restored, data, save.Rest, _ => { complete++; RunFlow.CompleteNode(restored); });

            Assert.IsTrue(session.Result.Upgraded);
            Assert.IsTrue(restored.Deck.Single(c => c.InstanceId == card.InstanceId).Upgraded);
            Assert.IsTrue(session.Continue());
            CollectionAssert.AreEqual(before, restored.Deck.Select(c => c.Upgraded).ToArray());
            Assert.AreEqual(1, complete);
        }

        [Test]
        public void RestSaveAndContinue_PersistResultThenAdvanceNodeOnce()
        {
            var data = StageOneBattleSim.Loaded();
            var run = RunFlow.NewRun("RUN-REST-STORE", 24, "NEC", 80, StageOneBattleSim.NecStartDeck, new[] { "REL_BLOOD_CHALICE" });
            run.StageIndex = 7;
            run.CurrentHp = 50;
            int before = run.CurrentHp;
            Assert.IsTrue(RestFlow.Heal(run, data));
            var result = new RestScreenResult { NodeId = run.CurrentNodeId, Healed = true, HpBefore = before, HpAfter = run.CurrentHp, MaxHp = run.MaxHp };
            var store = new SaveFileStore("save", new MemorySaveFileSystem(), StageOneBattleSim.Loaded());

            Assert.IsTrue(store.SaveRestResult(run, result));
            Assert.AreEqual(RunSavePhase.RestPending, store.LoadRun().Phase);
            Assert.IsTrue(store.ContinueRestAndPersist(store.LoadRun()));
            var next = store.LoadRun();
            var restored = RunSave.Restore(next, StageOneBattleSim.Loaded());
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
            Assert.Throws<InvalidOperationException>(() => RunSave.Restore(save, StageOneBattleSim.Loaded()));

            save = RunSave.Capture(Floor2BossEntry(), RunSavePhase.Map);
            save.Deck[1].InstanceId = save.Deck[0].InstanceId;
            Assert.Throws<InvalidOperationException>(() => RunSave.Restore(save, StageOneBattleSim.Loaded()));

            save = RunSave.Capture(Floor2BossEntry(), RunSavePhase.Map);
            save.Floor = 0;
            Assert.Throws<InvalidOperationException>(() => RunSave.Restore(save, StageOneBattleSim.Loaded()));

            save = RunSave.Capture(Floor2BossEntry(), RunSavePhase.Map);
            save.StageIndex = 9;
            Assert.Throws<InvalidOperationException>(() => RunSave.Restore(save, StageOneBattleSim.Loaded()));

            save = RunSave.Capture(Floor2BossEntry(), RunSavePhase.Map);
            save.SaveVersion = 99;
            Assert.Throws<InvalidOperationException>(() => RunSave.Restore(save, StageOneBattleSim.Loaded()));
        }

        [Test]
        public void FiveFloorMapSave_RoundTripsThroughFileStore()
        {
            var run = RunFlow.NewRun("RUN-5", 7, "NEC", 80, StageOneBattleSim.NecStartDeck,
                new[] { "REL_BLOOD_CHALICE" }, mode: RunMode.FiveFloors);
            for (int i = 0; i < 18; i++) RunFlow.CompleteNode(run);

            var files = new MemorySaveFileSystem();
            var store = new SaveFileStore("save", files, StageOneBattleSim.Loaded());
            Assert.IsTrue(store.SaveRun(RunSave.Capture(run, RunSavePhase.Map)));
            var saved = store.LoadRun();
            Assert.AreEqual(2, saved.SaveVersion);
            var restored = RunSave.Restore(saved, StageOneBattleSim.Loaded());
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
            Assert.Throws<InvalidOperationException>(() => RunSave.Restore(save, StageOneBattleSim.Loaded()));
        }

        [Test]
        public void LegacyV1Slot_RestoresTwoFloorsAndWritesV1Again()
        {
            var files = new MemorySaveFileSystem();
            var store = new SaveFileStore("save", files, StageOneBattleSim.Loaded());
            files.WriteAllText(System.IO.Path.Combine("save", "save_slot_0.json"), VersionOneSaveJson(7));
            var restored = RunSave.Restore(store.LoadRun(), StageOneBattleSim.Loaded());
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
            Assert.Throws<InvalidOperationException>(() => RunSave.Restore(SaveJson.Read(json), StageOneBattleSim.Loaded()));
            string exponentSeed = VersionOneSaveJson(7).Replace("\"RngSeed\":7", "\"RngSeed\":7e0");
            Assert.Throws<InvalidOperationException>(() => RunSave.Restore(SaveJson.Read(exponentSeed), StageOneBattleSim.Loaded()));
        }

        [Test]
        public void SaveFileStore_DiscardsUnsupportedRunVersion()
        {
            var files = new MemorySaveFileSystem();
            var store = new SaveFileStore("save", files, StageOneBattleSim.Loaded());
            files.WriteAllText(System.IO.Path.Combine("save", "save_slot_0.json"), "{\"SaveVersion\":99}");

            var error = Assert.Throws<UnsupportedRunSaveVersionException>(() => store.LoadRun());
            Assert.AreEqual(99, error.Version);
            Assert.IsFalse(files.Exists(System.IO.Path.Combine("save", "save_slot_0.json")));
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
            var store = new SaveFileStore("save", files, StageOneBattleSim.Loaded());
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
            var pending = RewardFlow.ForBattle(run, NodeKind.Battle, StageOneBattleSim.Loaded());
            pending.Gold = 12;
            pending.CardChoices = new System.Collections.Generic.List<string> { "NEC_MON_004", "NEC_MON_006" };
            var save = SaveJson.Read(SaveJson.Write(RunSave.CaptureRewardPending(run, pending, selectedCard: 1)));
            var restored = RunSave.Restore(save, StageOneBattleSim.Loaded());
            var reward = RunSave.RestoreReward(save, restored, StageOneBattleSim.Loaded());

            Assert.AreEqual(RunSavePhase.RewardPending, save.Phase);
            Assert.AreEqual(1, save.Reward.SelectedCard);
            Assert.IsTrue(RewardFlow.Confirm(restored, reward, save.Reward.SelectedCard, null));
            Assert.IsFalse(RewardFlow.Confirm(restored, reward, save.Reward.SelectedCard, null));
            Assert.AreEqual(12, restored.Gold);
            Assert.AreEqual(11, restored.Deck.Count);
        }

#if UNITY_EDITOR
        [Test]
        public void FirstBuildScene_ContainsAnEnabledRunMapView()
        {
            var entry = System.Array.Find(UnityEditor.EditorBuildSettings.scenes, scene => scene.enabled);
            Assert.NotNull(entry);
            var scene = UnityEditor.SceneManagement.EditorSceneManager.OpenPreviewScene(entry.path);
            try
            {
                Assert.IsTrue(scene.GetRootGameObjects().Any(root =>
                    root.GetComponentsInChildren<UnityEngine.MonoBehaviour>().Any(view =>
                        view != null && view.enabled && view.GetType().FullName == "DarkLegion.UI.RunMapView")));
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
            var store = new SaveFileStore("save", new MemorySaveFileSystem(), StageOneBattleSim.Loaded());
            var entry = RunSave.Capture(run, RunSavePhase.BattleEntry);
            Assert.IsTrue(store.SaveRun(entry));
            Assert.IsFalse(store.ConfirmRewardAndPersist(store.LoadRun(), null, null));
            Assert.AreEqual("F1-N1", RunSave.Restore(store.LoadRun(), StageOneBattleSim.Loaded()).CurrentNodeId);

            var reward = RewardFlow.ForBattle(run, NodeKind.Battle, StageOneBattleSim.Loaded());
            reward.Gold = 12;
            var pending = RunSave.CaptureRewardPending(run, reward);
            Assert.IsTrue(store.SaveRun(pending));
            Assert.AreEqual("F1-N1", RunSave.Restore(store.LoadRun(), StageOneBattleSim.Loaded()).CurrentNodeId);
            Assert.IsTrue(store.ConfirmRewardAndPersist(store.LoadRun(), null, null));

            var nextRun = RunSave.Restore(store.LoadRun(), StageOneBattleSim.Loaded());
            Assert.AreEqual("F1-N2", nextRun.CurrentNodeId);
            Assert.IsTrue(store.SaveRun(RunSave.Capture(nextRun, RunSavePhase.BattleEntry)));
            Assert.IsFalse(store.ConfirmRewardAndPersist(pending, null, null));
            var resumed = store.LoadRun();
            Assert.AreEqual(RunSavePhase.BattleEntry, resumed.Phase);
            Assert.AreEqual("F1-N2", RunSave.Restore(resumed, StageOneBattleSim.Loaded()).CurrentNodeId);
            Assert.AreEqual(12, RunSave.Restore(resumed, StageOneBattleSim.Loaded()).Gold);
        }

        [Test]
        public void RewardConfirmation_PersistsPayoutAndNodeAdvanceAsOneRunTransition()
        {
            var run = RunFlow.NewRun("RUN-REWARD-STORE", 22, "NEC", 80, StageOneBattleSim.NecStartDeck, new[] { "REL_BLOOD_CHALICE" });
            var reward = RewardFlow.ForBattle(run, NodeKind.Battle, StageOneBattleSim.Loaded());
            reward.Gold = 12;
            reward.CardChoices = new System.Collections.Generic.List<string> { "NEC_MON_004" };
            var pending = RunSave.CaptureRewardPending(run, reward);
            var store = new SaveFileStore("save", new MemorySaveFileSystem(), StageOneBattleSim.Loaded());

            Assert.IsTrue(store.SaveRun(pending));
            Assert.IsTrue(store.ConfirmRewardAndPersist(pending, 0, null));
            Assert.IsFalse(store.ConfirmRewardAndPersist(pending, null, null));
            var next = store.LoadRun();
            var restored = RunSave.Restore(next, StageOneBattleSim.Loaded());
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
            var store = new SaveFileStore("save", new MemorySaveFileSystem(), StageOneBattleSim.Loaded());
            Assert.IsTrue(store.SaveRun(pending));

            bool endsRun = mode == RunMode.TwoFloors;
            var settlement = endsRun ? new SettlementPendingDTO
            {
                RunId = run.RunId, Outcome = RunOutcome.Victory, ReachedFloor = 2, ReachedStageIndex = 8
            } : null;
            Assert.IsTrue(store.ConfirmRewardAndPersist(pending, null, null, settlement));
            var committed = store.LoadRun();
            var restored = RunSave.Restore(committed, StageOneBattleSim.Loaded());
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
            Assert.AreEqual(PlayResult.Ok, battle.PlayCard(prayer, first));
            battle.Queue.Process();
            Assert.IsFalse(first.IsDead);
            Assert.AreEqual(0, first.Statuses.Stacks(StatusType.Burn));
            Assert.AreEqual(5, battle.EffectiveAttack(first));

            battle.EndTurn();
            Assert.AreEqual(3, battle.EffectiveAttack(first));
            Assert.AreEqual(3, battle.EffectiveAttack(late));
            battle.StartPlayerTurn();
            Assert.AreEqual(1, first.Statuses.Stacks(StatusType.Burn));
            Assert.AreEqual(1, late.Statuses.Stacks(StatusType.Burn));
            Assert.AreEqual(5, battle.EffectiveAttack(first));
            Assert.AreEqual(5, battle.EffectiveAttack(late));
        }

        [Test]
        public void RewardConfirmation_WriteFailureLeavesPendingRewardForSafeRetry()
        {
            var run = RunFlow.NewRun("RUN-REWARD-FAIL", 23, "NEC", 80, StageOneBattleSim.NecStartDeck, new[] { "REL_BLOOD_CHALICE" });
            var reward = RewardFlow.ForBattle(run, NodeKind.Battle, StageOneBattleSim.Loaded());
            reward.Gold = 7;
            var pending = RunSave.CaptureRewardPending(run, reward);
            var files = new MemorySaveFileSystem();
            var store = new SaveFileStore("save", files, StageOneBattleSim.Loaded());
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
            RunFlow.Forfeit(run);
            var settlement = new SettlementPendingDTO { RunId = run.RunId, Outcome = run.Outcome, ReachedFloor = 1, ReachedStageIndex = 3, MetaSoul = 9, Stats = new MetaStatsDTO { TotalFusion = 2, FloorClearCount = new[] { 1, 0, 0, 0, 0 } }, NewAchievements = { "ACH_TEST" } };
            var save = SaveJson.Read(SaveJson.Write(RunSave.CaptureSettlement(run, settlement)));
            Assert.AreEqual(RunOutcome.Forfeit, RunSave.Restore(save, StageOneBattleSim.Loaded()).Outcome);
            var files = new MemorySaveFileSystem();
            var store = new SaveFileStore("save", files, StageOneBattleSim.Loaded());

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
            var store = new SaveFileStore("save", new MemorySaveFileSystem(), StageOneBattleSim.Loaded());

            Assert.IsTrue(store.SaveRun(save));
            Assert.IsTrue(store.LoadRun().TutorialCompleted);
            Assert.IsTrue(store.LoadRun().TutorialCompleted);
            Assert.IsTrue(store.LoadMeta().TutorialDone);
        }

        [Test]
        public void EventResult_RestoresAppliedOutcomeWithoutApplyingAgain()
        {
            var data = StageOneBattleSim.Loaded();
            var run = RunFlow.NewRun("RUN-EVENT", 11, "NEC", 80, StageOneBattleSim.NecStartDeck, new[] { "REL_BLOOD_CHALICE" });
            run.StageIndex = 2;
            run.CurrentHp = 60;
            var session = new EventScreenSession(run.Floor, "EVT_FORGOTTEN_SHRINE", run, data);
            Assert.IsTrue(session.Choose(1));
            Assert.AreEqual(75, run.CurrentHp);
            var save = SaveJson.Read(SaveJson.Write(RunSave.CaptureEventPending(run, session.CapturePending())));
            var restoredRun = RunSave.Restore(save, StageOneBattleSim.Loaded());
            int hp = restoredRun.CurrentHp;
            int continued = 0;
            var restoredSession = EventScreenSession.RestorePending(restoredRun, data, save.Reward.Event, _ => { continued++; RunFlow.CompleteNode(restoredRun); });

            Assert.AreEqual(EventScreenPhase.Result, restoredSession.Phase);
            Assert.AreEqual(75, restoredSession.Result.HpAfter);
            Assert.AreEqual(hp, restoredRun.CurrentHp);
            Assert.IsTrue(restoredSession.Continue());
            Assert.IsFalse(restoredSession.Continue());
            Assert.AreEqual(1, continued);
            Assert.AreEqual(1, restoredRun.VisitedNodeIds.Count(id => id == "F1-N3"));
        }

        [Test]
        public void EventPicking_RestoresChoiceAndAppliesCostOnlyOnFinalConfirmation()
        {
            var data = StageOneBattleSim.Loaded();
            var run = RunFlow.NewRun("RUN-EVENT-PICK", 12, "NEC", 80, StageOneBattleSim.NecStartDeck, new[] { "REL_BLOOD_CHALICE" });
            run.StageIndex = 2;
            run.Gold = 9;
            var session = new EventScreenSession(run.Floor, "EVT_WANDER_MERCHANT", run, data);
            Assert.IsTrue(session.Choose(1));
            Assert.AreEqual(9, run.Gold, "선택 중에는 비용을 적용하지 않는다");
            Assert.IsTrue(session.SelectCard(1));
            var save = SaveJson.Read(SaveJson.Write(RunSave.CaptureEventPending(run, session.CapturePending())));
            var restored = RunSave.Restore(save, StageOneBattleSim.Loaded());
            var pending = EventScreenSession.RestorePending(restored, data, save.Reward.Event);

            Assert.AreEqual(EventScreenPhase.Picking, pending.Phase);
            Assert.IsTrue(pending.CanConfirm);
            Assert.IsTrue(pending.Confirm());
            Assert.AreEqual(1, restored.Gold);
            Assert.AreEqual(11, restored.Deck.Count);
            Assert.IsFalse(pending.Confirm());
            Assert.AreEqual(1, restored.Gold);
            Assert.AreEqual(11, restored.Deck.Count);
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
            var restored = RunSave.Restore(save, StageOneBattleSim.Loaded());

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
            var store = new SaveFileStore("save", new MemorySaveFileSystem(), StageOneBattleSim.Loaded());

            Assert.IsTrue(store.SaveEventResult(run, pending));
            Assert.IsTrue(store.ContinueEventAndPersist(store.LoadRun()));
            var save = store.LoadRun();
            Assert.AreEqual(RunSavePhase.BattleEntry, save.Phase);
            Assert.IsTrue(save.BattleEntryEvent.Outcome.ForcedBattle);
            Assert.AreEqual("F1-N3", RunSave.Restore(save, StageOneBattleSim.Loaded()).CurrentNodeId);
        }

        [Test]
        public void DeleteSettledRun_PreservesSlotUntilMetaPayoutIsCommitted()
        {
            var store = new SaveFileStore("save", new MemorySaveFileSystem(), StageOneBattleSim.Loaded());
            Assert.IsFalse(store.HasRunSlot);
            var run = Floor2BossEntry();
            RunFlow.Forfeit(run);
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
            var store = new SaveFileStore("save", files, StageOneBattleSim.Loaded());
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

#if CHECKPOINT_DIAGNOSTICS
        [Test]
        public void CheckpointDiagnostics_DistinguishesMissingCheckpointAndRejectedAction()
        {
            var store = new SaveFileStore("isolated", new MemorySaveFileSystem(), StageOneBattleSim.Loaded());
            var before = RunSave.Capture(ShopRun(), RunSavePhase.Map);
            Assert.IsFalse(store.EnterShopAndPersist(before, StageOneBattleSim.Loaded()));
            Assert.AreEqual("CHECKPOINT_MISSING", store.LastCheckpointDiagnostic.Code);
            Assert.IsFalse(store.LeaveShopAndPersist(before));
            Assert.AreEqual("ACTION_REJECTED", store.LastCheckpointDiagnostic.Code);
        }
        [Test]
        public void CheckpointDiagnostics_ClassifiesFailuresAndClearsPreviousResult()
        {
            var files = new MemorySaveFileSystem();
            var store = new SaveFileStore("isolated", files, StageOneBattleSim.Loaded());
            var data = StageOneBattleSim.Loaded();
            var before = RunSave.Capture(ShopRun(), RunSavePhase.Map);
            Assert.IsFalse(store.EnterShopAndPersist(null, data));
            Assert.AreEqual("EXPECTED_CHECKPOINT_MISSING", store.LastCheckpointDiagnostic.Code);
            var wrongPhase = RunSave.Capture(ShopRun(), RunSavePhase.BattleEntry);
            Assert.IsFalse(store.EnterShopAndPersist(wrongPhase, data));
            Assert.AreEqual("INVALID_RUN_PHASE", store.LastCheckpointDiagnostic.Code);
            var invalid = RunSave.Capture(ShopRun(), RunSavePhase.Map);
            invalid.SaveVersion = -1;
            Assert.IsFalse(store.EnterShopAndPersist(invalid, data));
            Assert.AreEqual("RESTORE_FAILED", store.LastCheckpointDiagnostic.Code);
            Assert.AreEqual("InvalidOperationException", store.LastCheckpointDiagnostic.ExceptionType);
            Assert.IsTrue(store.SaveRun(before));
            files.FailRead = true;
            Assert.IsFalse(store.EnterShopAndPersist(before, data));
            Assert.AreEqual("SAVE_READ_FAILED", store.LastCheckpointDiagnostic.Code);
            Assert.AreEqual("ReadSlot", store.LastCheckpointDiagnostic.Stage);
            Assert.AreEqual("IOException", store.LastCheckpointDiagnostic.ExceptionType);
            files.FailRead = false;
            files.FailReplace = true;
            Assert.IsFalse(store.EnterShopAndPersist(before, data));
            Assert.AreEqual("SAVE_WRITE_FAILED", store.LastCheckpointDiagnostic.Code);
            Assert.AreEqual("ReplaceFile", store.LastCheckpointDiagnostic.Stage);
            Assert.AreEqual("IOException", store.LastCheckpointDiagnostic.ExceptionType);
            files.FailReplace = false;
            Assert.IsTrue(store.EnterShopAndPersist(before, data));
            Assert.IsNull(store.LastCheckpointDiagnostic);
            Assert.IsFalse(store.EnterShopAndPersist(before, data));
            Assert.AreEqual("CHECKPOINT_MISMATCH", store.LastCheckpointDiagnostic.Code);
            var stageOne = RunSave.Capture(ShopRun(2, RunMode.TwoFloors), RunSavePhase.Map);
            Assert.IsFalse(store.EnterShopAndPersist(stageOne, data));
            Assert.AreEqual("STAGE_ONE_REJECTED", store.LastCheckpointDiagnostic.Code);
        }
#endif
        private static RunState ShopRun(int floor = 3, RunMode mode = RunMode.FiveFloors)
        {
            var run = RunFlow.NewRun("RUN-SHOP", 7, "NEC", 80, StageOneBattleSim.NecStartDeck,
                Array.Empty<string>(), mode: mode);
            run.Floor = floor;
            run.StageIndex = 5;
            run.Gold = 500;
            return run;
        }

        [TestCase(2)]
        [TestCase(3)]
        [TestCase(4)]
        [TestCase(5)]
        public void Shop_EntersAtSixAndPersistsStableDistinctStock(int floor)
        {
            var data = StageOneBattleSim.Loaded();
            var run = ShopRun(floor);
            var store = new SaveFileStore("shop", new MemorySaveFileSystem(), StageOneBattleSim.Loaded());
            var before = RunSave.Capture(run, RunSavePhase.Map);
            Assert.IsTrue(store.SaveRun(before));
            Assert.IsTrue(store.EnterShopAndPersist(before, data));
            Assert.IsFalse(store.EnterShopAndPersist(before, data));

            var restored = RunSave.Restore(store.LoadRun(), StageOneBattleSim.Loaded());
            var offers = ShopFlow.Offers(restored, data);
            Assert.AreEqual(7, offers.Count);
            Assert.AreEqual(5, offers.Take(5).Select(x => x.Id).Distinct().Count());
            Assert.IsTrue(offers.Take(5).All(x => x.Price == 35 || x.Price == 55));
            Assert.AreEqual(120, offers[5].Price);
            Assert.AreEqual(25, offers[6].Price);

            var other = ShopRun(floor);
            var secondStore = new SaveFileStore("shop2", new MemorySaveFileSystem(), StageOneBattleSim.Loaded());
            var otherSave = RunSave.Capture(other, RunSavePhase.Map);
            Assert.IsTrue(secondStore.SaveRun(otherSave));
            Assert.IsTrue(secondStore.EnterShopAndPersist(otherSave, data));
            CollectionAssert.AreEqual(offers.Select(x => x.Id),
                ShopFlow.Offers(RunSave.Restore(secondStore.LoadRun(), StageOneBattleSim.Loaded()), data).Select(x => x.Id));
        }

        [Test]
        public void Shop_PurchaseFailureAndStaleReplayNeverDoubleChargeOrGrant()
        {
            var data = StageOneBattleSim.Loaded();
            var files = new MemorySaveFileSystem();
            var store = new SaveFileStore("shop", files, StageOneBattleSim.Loaded());
            var initial = RunSave.Capture(ShopRun(), RunSavePhase.Map);
            Assert.IsTrue(store.SaveRun(initial));
            Assert.IsTrue(store.EnterShopAndPersist(initial, data));

            var open = store.LoadRun();
            var card = ShopFlow.Offers(RunSave.Restore(open, StageOneBattleSim.Loaded()), data)[0];
            var serialized = SaveJson.Write(open);
            files.FailReplace = true;
            Assert.IsFalse(store.BuyShopItemAndPersist(open, data, card.Slot));
            Assert.AreEqual(serialized, SaveJson.Write(store.LoadRun()));
            files.FailReplace = false;

            Assert.IsTrue(store.BuyShopItemAndPersist(open, data, card.Slot));
            var after = store.LoadRun();
            Assert.AreEqual(500 - card.Price, after.Gold);
            Assert.AreEqual(11, after.Deck.Count);
            Assert.AreEqual(card.Id, after.Deck.Last().CardId);
            Assert.IsFalse(store.BuyShopItemAndPersist(open, data, card.Slot));
            Assert.IsFalse(store.BuyShopItemAndPersist(after, data, card.Slot));
            Assert.AreEqual(SaveJson.Write(after), SaveJson.Write(store.LoadRun()));
        }

        [Test]
        public void Shop_RefreshKeepsSoldAndNonCardSlotsAndChargesAfterFreeRefresh()
        {
            var data = StageOneBattleSim.Loaded();
            var store = new SaveFileStore("shop", new MemorySaveFileSystem(), StageOneBattleSim.Loaded());
            var initial = RunSave.Capture(ShopRun(), RunSavePhase.Map);
            Assert.IsTrue(store.SaveRun(initial));
            Assert.IsTrue(store.EnterShopAndPersist(initial, data));
            Assert.IsTrue(store.BuyShopItemAndPersist(store.LoadRun(), data, 0));
            var before = store.LoadRun();
            Assert.IsTrue(store.RefreshShopAndPersist(before, data));
            Assert.IsFalse(store.RefreshShopAndPersist(before, data));
            var free = store.LoadRun();
            Assert.AreEqual(before.Gold, free.Gold);
            Assert.AreEqual(1, free.Shop.RefreshCount);
            Assert.AreEqual(before.Shop.StockIds[0], free.Shop.StockIds[0]);
            CollectionAssert.AreEqual(before.Shop.StockIds.Skip(5), free.Shop.StockIds.Skip(5));
            Assert.AreEqual(5, free.Shop.StockIds.Take(5).Distinct().Count());
            CollectionAssert.AreEqual(new[] { 0 }, free.Shop.PurchasedSlots);
            Assert.IsTrue(store.RefreshShopAndPersist(free, data));
            var paid = store.LoadRun();
            Assert.AreEqual(before.Gold - 15, paid.Gold);
            Assert.AreEqual(2, paid.Shop.RefreshCount);
            Assert.IsTrue(store.LeaveShopAndPersist(paid));
            Assert.IsFalse(store.LeaveShopAndPersist(paid));
            var after = store.LoadRun();
            Assert.IsNull(after.Shop);
            Assert.AreEqual("F3-N7", after.Map.CurrentNodeId);
            Assert.AreEqual(1, after.FusionCharge);
        }

        [Test]
        public void Shop_RemovalUsesCursePriceAndTwoPerRunLimit()
        {
            var run = ShopRun();
            int curse = run.AddCard("CUR_003").InstanceId;
            int locked = run.AddCard("CUR_004").InstanceId;
            var data = StageOneBattleSim.Loaded();
            var store = new SaveFileStore("shop", new MemorySaveFileSystem(), StageOneBattleSim.Loaded());
            var initial = RunSave.Capture(run, RunSavePhase.Map);
            Assert.IsTrue(store.SaveRun(initial));
            Assert.IsTrue(store.EnterShopAndPersist(initial, data));
            var open = store.LoadRun();
            Assert.IsFalse(store.RemoveShopCardAndPersist(open, data, locked));
            Assert.IsTrue(store.RemoveShopCardAndPersist(open, data, curse));
            var once = store.LoadRun();
            Assert.AreEqual(380, once.Gold);
            Assert.IsFalse(store.RemoveShopCardAndPersist(once, data, curse));
            Assert.IsTrue(store.RemoveShopCardAndPersist(once, data, 1));
            var twice = store.LoadRun();
            Assert.AreEqual(300, twice.Gold);
            Assert.AreEqual(2, twice.ShopRemovalsUsed);
            Assert.IsFalse(store.RemoveShopCardAndPersist(twice, data, 2));
        }

        [Test]
        public void Consumables_OnlyMapUsePersistsHealAndCurseRemoval()
        {
            var run = ShopRun();
            run.StageIndex = 6;
            run.CurrentHp = 70;
            run.Consumables.AddRange(new[] { "CON_HP_SMALL", "CON_PURIFY" });
            int curse = run.AddCard("CUR_003").InstanceId;
            int locked = run.AddCard("CUR_004").InstanceId;
            var data = StageOneBattleSim.Loaded();
            var store = new SaveFileStore("shop", new MemorySaveFileSystem(), StageOneBattleSim.Loaded());
            var entry = RunSave.Capture(run, RunSavePhase.BattleEntry);
            Assert.IsTrue(store.SaveRun(entry));
            Assert.IsFalse(store.UseConsumableAndPersist(entry, data, 0));

            var map = RunSave.Capture(run, RunSavePhase.Map);
            Assert.IsTrue(store.SaveRun(map));
            Assert.IsTrue(store.UseConsumableAndPersist(map, data, 0));
            Assert.IsFalse(store.UseConsumableAndPersist(map, data, 0));
            var healed = store.LoadRun();
            Assert.AreEqual(80, healed.Player.CurrentHp);
            CollectionAssert.AreEqual(new[] { "CON_PURIFY" }, healed.Consumables);
            Assert.IsFalse(store.UseConsumableAndPersist(healed, data, 0, locked));
            Assert.IsTrue(store.UseConsumableAndPersist(healed, data, 0, curse));
            var restored = RunSave.Restore(store.LoadRun(), StageOneBattleSim.Loaded());
            Assert.IsEmpty(restored.Consumables);
            Assert.IsFalse(restored.Deck.Any(c => c.InstanceId == curse));
            var battle = RunBattle.Start(restored, data);
            Assert.AreEqual(80, battle.Player.CurrentHP);
            Assert.IsFalse(battle.Player.Deck.DrawPile.Any(c => c.CardId == "CUR_003"));
            Assert.IsTrue(battle.Player.Deck.DrawPile.Any(c => c.CardId == "CUR_004"));
        }

        [Test]
        public void Shop_RelicAndConsumablePurchaseRespectPriceAndInventoryCapacity()
        {
            var data = StageOneBattleSim.Loaded();
            var run = ShopRun(4);
            run.Gold = 145;
            run.Consumables.AddRange(new[] { "CON_HP_SMALL", "CON_PURIFY" });
            var store = new SaveFileStore("shop", new MemorySaveFileSystem(), StageOneBattleSim.Loaded());
            var initial = RunSave.Capture(run, RunSavePhase.Map);
            Assert.IsTrue(store.SaveRun(initial));
            Assert.IsTrue(store.EnterShopAndPersist(initial, data));

            var open = store.LoadRun();
            var stock = ShopFlow.Offers(RunSave.Restore(open, StageOneBattleSim.Loaded()), data);
            Assert.IsTrue(store.BuyShopItemAndPersist(open, data, 5));
            var afterRelic = store.LoadRun();
            Assert.AreEqual(25, afterRelic.Gold);
            Assert.AreEqual(stock[5].Id, afterRelic.Relics.Single().RelicId);
            Assert.IsFalse(store.BuyShopItemAndPersist(afterRelic, data, 0));

            var full = ShopRun(4);
            full.Consumables.AddRange(new[] { "CON_HP_SMALL", "CON_PURIFY", "CON_HP_SMALL" });
            var fullStore = new SaveFileStore("full", new MemorySaveFileSystem(), StageOneBattleSim.Loaded());
            var fullInitial = RunSave.Capture(full, RunSavePhase.Map);
            Assert.IsTrue(fullStore.SaveRun(fullInitial));
            Assert.IsTrue(fullStore.EnterShopAndPersist(fullInitial, data));
            var fullOpen = fullStore.LoadRun();
            Assert.IsFalse(fullStore.BuyShopItemAndPersist(fullOpen, data, 6));
            Assert.AreEqual(SaveJson.Write(fullOpen), SaveJson.Write(fullStore.LoadRun()));

            Assert.IsTrue(store.BuyShopItemAndPersist(afterRelic, data, 6));
            var afterItem = store.LoadRun();
            Assert.AreEqual(0, afterItem.Gold);
            Assert.AreEqual(3, afterItem.Consumables.Count);
            Assert.AreEqual(stock[6].Id, afterItem.Consumables.Last());
            Assert.IsFalse(store.BuyShopItemAndPersist(afterItem, data, 6));
        }

        [Test]
        public void Shop_SimultaneousRequestsCommitOnlyOnceAcrossStores()
        {
            var data = StageOneBattleSim.Loaded();
            var files = new MemorySaveFileSystem();
            var a = new SaveFileStore("shop", files, StageOneBattleSim.Loaded());
            var b = new SaveFileStore("shop", files, StageOneBattleSim.Loaded());
            var initial = RunSave.Capture(ShopRun(), RunSavePhase.Map);
            Assert.IsTrue(a.SaveRun(initial));
            Assert.IsTrue(a.EnterShopAndPersist(initial, data));
            var open = a.LoadRun();
            bool first = false, second = false;
            System.Threading.Tasks.Parallel.Invoke(
                () => first = a.BuyShopItemAndPersist(open, data, 0),
                () => second = b.BuyShopItemAndPersist(open, data, 0));
            Assert.AreNotEqual(first, second);
            Assert.AreEqual(11, a.LoadRun().Deck.Count);
        }

        [Test]
        public void Shop_TwoFloorRunStillUsesEventAndCannotOpenShop()
        {
            var run = ShopRun(2, RunMode.TwoFloors);
            var store = new SaveFileStore("stage-one", new MemorySaveFileSystem(), StageOneBattleSim.Loaded());
            var before = RunSave.Capture(run, RunSavePhase.Map);
            Assert.IsTrue(store.SaveRun(before));
            Assert.AreEqual(NodeKind.Event, RunMap.KindOf(run.Floor, run.Node, run.Stage1Build));
            Assert.IsFalse(store.EnterShopAndPersist(before, StageOneBattleSim.Loaded()));
            Assert.AreEqual(SaveJson.Write(before), SaveJson.Write(store.LoadRun()));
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
