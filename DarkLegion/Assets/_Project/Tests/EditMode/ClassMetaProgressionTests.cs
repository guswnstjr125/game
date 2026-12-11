using System.Collections.Generic;
using System.Linq;
using DarkLegion.Core;
using NUnit.Framework;

namespace DarkLegion.Tests.EditMode
{
    [Category("Stage2")]
    public sealed class ClassMetaProgressionTests
    {
        [Test]
        public void FreshMeta_OnlyNecStartsAndUnlockedClassUsesItsCanonicalLoadoutAndSnapshot()
        {
            var meta = MetaSaveDTO.New();
            var options = ClassSelectionFlow.List(meta);
            Assert.AreEqual(new[] { "NEC", "ELE", "BEA", "HOL", "NEU" }, options.Select(x => x.ClassId).ToArray());
            Assert.AreEqual(ClassAvailability.Unlocked, options[0].Availability);
            Assert.AreEqual(ClassAvailability.Locked, options[1].Availability);
            meta.MetaSoul = 80;
            Assert.AreEqual(ClassAvailability.Purchasable, ClassSelectionFlow.List(meta)[1].Availability);
            Assert.AreEqual(ClassAvailability.Locked, options[2].Availability);
            Assert.AreEqual(0, options[2].Progress);
            Assert.AreEqual(1, options[2].Target);
            Assert.Throws<System.InvalidOperationException>(() => ClassSelectionFlow.StartNewRun("LOCKED", 2, "BEA", meta));

            meta.UnlockedClasses.Add("ELE");
            meta.UnlockedCards.Add("UNL_CARD_RARE_T1");
            meta.UnlockedCards.Add("UNL_CARD_LEG");
            meta.UnlockedRelics.Add("UNL_RELIC_BOSS");
            var run = ClassSelectionFlow.StartNewRun("ELE-RUN", 3, "ELE", meta);
            CollectionAssert.AreEqual(new[]
            {
                "ELE_MON_001", "ELE_MON_002", "ELE_MON_003", "ELE_MON_004", "ELE_SKL_001",
                "ELE_SKL_002", "ELE_ACT_001", "NEU_MON_003", "NEU_MON_006", "NEU_ACT_001"
            }, run.Deck.Select(c => c.CardId));
            CollectionAssert.AreEqual(new[] { "REL_CORRUPT_CHALICE" }, run.Relics);
            Assert.AreEqual(80, run.MaxHp);
            Assert.AreEqual(0, run.Gold);
            Assert.IsTrue(run.RareCardsUnlocked);
            Assert.IsTrue(run.LegendaryCardsUnlocked);
            CollectionAssert.AreEqual(new[] { "UNL_RELIC_BOSS" }, run.UnlockedRelicsAtStart);
            Assert.AreEqual("ELE", meta.Stats.LastClass);

            run.MetaProgress.TotalSacrifice = 12;
            run.MetaProgress.ZeroCostCardsPlayed = 2;
            run.MetaProgress.CardsPlayed = 3;
            var restored = RunSave.Restore(SaveJson.Read(SaveJson.Write(RunSave.Capture(run, RunSavePhase.Map))));
            Assert.AreEqual(3, restored.StartCrystal);
            Assert.IsTrue(restored.RareCardsUnlocked);
            Assert.IsTrue(restored.LegendaryCardsUnlocked);
            CollectionAssert.AreEqual(new[] { "UNL_RELIC_BOSS" }, restored.UnlockedRelicsAtStart);
            Assert.AreEqual(12, restored.MetaProgress.TotalSacrifice);
            Assert.AreEqual(2, restored.MetaProgress.ZeroCostCardsPlayed);
        }

        [Test]
        public void UnlockPurchase_RequiresProgressAndCannotSpendTwice()
        {
            var meta = MetaSaveDTO.New();
            meta.MetaSoul = 120;
            Assert.AreEqual(MetaUnlockResult.ConditionNotMet,
                MetaProgression.PurchaseUnlock(meta, "UNL_CLASS_BEA"));
            Assert.AreEqual(120, meta.MetaSoul);

            meta.Stats.FloorClearCount[1] = 1;
            Assert.AreEqual(MetaUnlockResult.Purchased, MetaProgression.PurchaseUnlock(meta, "UNL_CLASS_BEA"));
            Assert.AreEqual(0, meta.MetaSoul);
            CollectionAssert.Contains(meta.UnlockedClasses, "BEA");
            Assert.AreEqual(MetaUnlockResult.AlreadyUnlocked, MetaProgression.PurchaseUnlock(meta, "UNL_CLASS_BEA"));
            Assert.AreEqual(0, meta.MetaSoul);
            Assert.AreEqual(MetaUnlockResult.PostMvp, MetaProgression.PurchaseUnlock(meta, "UNL_RELIC_BOSS"));
            Assert.IsFalse(MetaProgression.GetUnlockProgress(meta, "UNL_RELIC_BOSS").Unlocked);

            meta.MetaSoul = 100;
            meta.Stats.FloorClearCount[0] = 3;
            Assert.AreEqual(MetaUnlockResult.Purchased, MetaProgression.PurchaseUnlock(meta, "UNL_CARD_RARE_T1"));
            Assert.AreEqual(0, meta.MetaSoul);
            meta.MetaSoul = 220;
            meta.MetaSigil = 2;
            meta.Stats.FloorClearCount[3] = 1;
            Assert.AreEqual(MetaUnlockResult.Purchased, MetaProgression.PurchaseUnlock(meta, "UNL_CARD_LEG"));
            Assert.AreEqual(0, meta.MetaSoul);
            Assert.AreEqual(0, meta.MetaSigil);

            var store = new SaveFileStore("meta-purchase", new MemoryFiles());
            meta.UnlockedClasses.Remove("BEA");
            meta.MetaSoul = 120;
            Assert.IsTrue(store.SaveMeta(meta));
            Assert.AreEqual(MetaUnlockResult.Purchased, store.PurchaseUnlockAndPersist("UNL_CLASS_BEA"));
            Assert.AreEqual(MetaUnlockResult.AlreadyUnlocked, store.PurchaseUnlockAndPersist("UNL_CLASS_BEA"));
            Assert.AreEqual(0, store.LoadMeta().MetaSoul);
        }

        [Test]
        public void ClassSelection_MvpRunsStartAt80AndNeuUnlockRecordDoesNotPermitPlay()
        {
            var meta = MetaSaveDTO.New();
            meta.UnlockedClasses.AddRange(new[] { "ELE", "BEA", "HOL", "NEU" });
            foreach (string classId in new[] { "NEC", "ELE", "BEA", "HOL" })
            {
                var run = ClassSelectionFlow.StartNewRun("RUN-" + classId, 17, classId, meta);
                CollectionAssert.AreEqual(ClassSelectionFlow.StartDeck(classId), run.Deck.Select(card => card.CardId));
                CollectionAssert.AreEqual(new[] { ClassSelectionFlow.StartRelic(classId) }, run.Relics);
                Assert.AreEqual(80, run.CurrentHp);
                Assert.AreEqual(80, run.MaxHp);
                Assert.AreEqual(3, run.StartCrystal);
            }
            meta.Stats.LastClass = "NEU";
            Assert.IsTrue(MetaProgression.IsClassUnlocked(meta, "NEU"));
            var neu = ClassSelectionFlow.List(meta).Single(x => x.ClassId == "NEU");
            Assert.IsTrue(neu.HasUnlockRecord);
            Assert.AreEqual(ClassAvailability.Locked, neu.Availability);
            Assert.Throws<System.InvalidOperationException>(() => ClassSelectionFlow.StartNewRun("NEU", 17, "NEU", meta));
            Assert.AreEqual("NEU", meta.Stats.LastClass);
            Assert.AreEqual("NEC", ClassSelectionFlow.LastSelectedClass(meta));
        }

        [TestCase("NEC", ClassAbility.Sacrifice, ClassAbility.Fusion)]
        [TestCase("ELE", ClassAbility.Fusion, ClassAbility.Sacrifice)]
        [TestCase("BEA", ClassAbility.Evolution, ClassAbility.Revive)]
        [TestCase("HOL", ClassAbility.Revive, ClassAbility.Evolution)]
        public void BattleEntry_PreservesClassAndRejectsForeignAbilityWithoutEffects(
            string classId, ClassAbility ownAbility, ClassAbility foreignAbility)
        {
            var data = StageOneBattleSim.Loaded();
            var meta = MetaSaveDTO.New();
            meta.UnlockedClasses.Add(classId);
            var run = ClassSelectionFlow.StartNewRun("CLASS", 19, classId, meta);
            run.CurrentHp = 73;
            run.StartCrystal = 4; // 레거시 저장에 있을 수 있는 값을 런 상태에 둔다.
            run.Relics.Clear(); // 콘텐츠 효과 없이 기본 Crystal을 확인한다.
            var battle = RunBattle.Start(run, data);
            Assert.AreEqual(classId, battle.Player.ClassId);
            Assert.AreEqual(73, battle.Player.CurrentHP);
            Assert.AreEqual(80, battle.Player.MaxHP.FinalValue);
            Assert.AreEqual(0, battle.Player.CurrentCrystal);
            battle.StartPlayerTurn();
            Assert.AreEqual(3, battle.Player.CurrentCrystal);
            var hand = battle.Player.Deck.Hand.ToArray();
            var snapshot = (battle.Random.ConsumedCount, battle.Events.NextJuSequence, battle.Events.NextEventSequence,
                battle.Queue.TotalEnqueued, battle.Player.CurrentCrystal, battle.Player.FusionCharge);
            Assert.IsTrue(battle.Player.CanUseClassAbility(ownAbility));
            Assert.IsFalse(battle.Player.CanUseClassAbility(foreignAbility));
            CollectionAssert.AreEqual(hand, battle.Player.Deck.Hand);
            Assert.AreEqual(snapshot, (battle.Random.ConsumedCount, battle.Events.NextJuSequence, battle.Events.NextEventSequence,
                battle.Queue.TotalEnqueued, battle.Player.CurrentCrystal, battle.Player.FusionCharge));

            battle.Player.NextTurnCrystal = 1;
            battle.CloseSession();
            Assert.AreEqual(3, battle.Player.CurrentCrystal, "종료된 세션의 정착 결과를 보존한다.");
            Assert.AreEqual(0, battle.Player.NextTurnCrystal);
            var next = RunBattle.Start(run, data);
            Assert.AreNotSame(battle.Player, next.Player);
            Assert.AreNotEqual(battle.SessionId, next.SessionId);
            Assert.AreEqual(classId, next.Player.ClassId);
            Assert.AreEqual(73, next.Player.CurrentHP);
            Assert.AreEqual(0, next.Player.CurrentCrystal);
            Assert.AreEqual(0, next.Player.NextTurnCrystal);
        }

        [Test]
        public void ClassInputs_InvalidOrNeuNeverEnterBattleOrChangeSelection()
        {
            var meta = MetaSaveDTO.New();
            Assert.Throws<System.ArgumentException>(() => ClassSelectionFlow.StartNewRun("CLASS", 19, null, meta));
            Assert.Throws<System.ArgumentException>(() => ClassSelectionFlow.StartNewRun("CLASS", 19, "COM", meta));
            Assert.Throws<System.InvalidOperationException>(() =>
                RunFlow.NewRun("CLASS", 19, "NEU", 80, System.Array.Empty<string>(), System.Array.Empty<string>()));
            var data = StageOneBattleSim.Loaded();
            var run = ClassSelectionFlow.StartNewRun("CLASS", 19, "NEC", meta);
            run.StartClass = "NEU";
            Assert.Throws<System.InvalidOperationException>(() => RunBattle.Start(run, data));
            Assert.Throws<System.InvalidOperationException>(() => RunBattle.StartForced(run, data));
            Assert.AreEqual("NEC", meta.Stats.LastClass);
        }

        [Test]
        public void NeuClearCondition_UsesFourNormalClassWinsAndNeverEnablesPlay()
        {
            var meta = MetaSaveDTO.New();
            var wins = meta.Stats.ClassWins;
            wins["NEC"] = 2;
            wins["ELE"] = 1;
            wins["BEA"] = 1;
            wins["NEU"] = 1;
            var before = ClassSelectionFlow.List(meta).Single(x => x.ClassId == "NEU");
            Assert.AreEqual(3, before.Progress);
            Assert.IsFalse(before.ConditionMet);
            wins["HOL"] = 1;
            var after = ClassSelectionFlow.List(meta).Single(x => x.ClassId == "NEU");
            Assert.AreEqual(4, after.Progress);
            Assert.IsTrue(after.ConditionMet);
            Assert.IsFalse(after.HasUnlockRecord);
            Assert.AreEqual(ClassAvailability.Locked, after.Availability);
        }

        [TestCase("NEC", ClassAbility.Sacrifice)]
        [TestCase("ELE", ClassAbility.Fusion)]
        [TestCase("BEA", ClassAbility.Evolution)]
        [TestCase("HOL", ClassAbility.CombatHeal, ClassAbility.Revive)]
        [TestCase("NEU", ClassAbility.Sacrifice, ClassAbility.Fusion, ClassAbility.Evolution, ClassAbility.CombatHeal)]
        [TestCase("COM")]
        public void EffectOwner_OnlyHasItsApprovedClassAbilities(string owner, params ClassAbility[] expected)
        {
            var abilities = (ClassAbility[])System.Enum.GetValues(typeof(ClassAbility));
            CollectionAssert.AreEquivalent(expected, abilities.Where(a => ClassAbilityRules.Allows(owner, a)).ToArray());
            Assert.IsFalse(ClassAbilityRules.Allows(owner, (ClassAbility)999));
        }

        [Test]
        public void T8_26_CommonConditionalPlayerRecovery_CannotDependOnSacrifice()
        {
            // 턴 시작은 공통 조건이며 의존하는 전용 능력이 없다.
            Assert.IsTrue(ClassAbilityRules.AllowsCommonConditionalPlayerRecovery(null));
            Assert.IsFalse(ClassAbilityRules.AllowsCommonConditionalPlayerRecovery(ClassAbility.Sacrifice));
        }

        [Test]
        public void OldVersionTwoSaveWithoutClassMetaFields_RestoresWithSafeDefaults()
        {
            const string json = "{\"SaveVersion\":2,\"RareCardsUnlocked\":false,\"LegendaryCardsUnlocked\":false,\"FinalJudgmentUsed\":false,\"RunId\":\"OLD-V2\",\"TutorialEnabled\":false,\"TutorialCompleted\":false,\"Phase\":\"Map\",\"Reward\":null,\"Player\":{\"CurrentHp\":80,\"MaxHp\":80},\"Deck\":[{\"InstanceId\":1,\"CardId\":\"NEC_MON_001\",\"UpgradeLevel\":0,\"FromFusion\":false}],\"NextCardInstanceId\":2,\"Map\":{\"CurrentNodeId\":\"F1-N1\",\"VisitedNodeIds\":[],\"NodeEventIds\":{}},\"Relics\":[],\"RngSeed\":11,\"StartClass\":\"NEC\",\"Floor\":1,\"StageIndex\":0,\"Gold\":0,\"FusionCharge\":0}";
            var restored = RunSave.Restore(SaveJson.Read(json));
            Assert.AreEqual(3, restored.StartCrystal);
            Assert.IsEmpty(restored.UnlockedRelicsAtStart);
            Assert.IsEmpty(restored.MetaProgress.ClearedFloors);
            Assert.IsTrue(restored.MetaProgress.NoAllyDeathThroughFloor2);
        }

        [Test]
        public void Settlement_AwardsFloorAndFirstClearAchievementOnceAcrossSaveRestore()
        {
            var files = new MemoryFiles();
            var store = new SaveFileStore("meta-settlement", files);
            var meta = MetaSaveDTO.New();
            Assert.IsTrue(store.SaveMeta(meta));

            var first = RunWithClear("META-F1-A", 1);
            first.MetaProgress.TotalSacrifice = 10;
            var settlement = MetaProgression.CreateSettlement(first, store.LoadMeta());
            Assert.AreEqual(70, settlement.MetaSoul, "층 클리어 40 + 첫 1층 업적 30");
            CollectionAssert.AreEqual(new[] { "ACH_CLEAR_F1" }, settlement.NewAchievements);
            Assert.AreEqual(1, settlement.Stats.FloorClearCount[0]);
            Assert.AreEqual(10, settlement.Stats.TotalSacrifice);
            Assert.IsTrue(store.SaveRun(RunSave.Capture(first, RunSavePhase.Map)), "기존 진행 중 런 체크포인트");
            Assert.IsTrue(store.SettleRunAndPersist(first));
            Assert.AreEqual(RunSavePhase.SettlementPending, store.LoadRun().Phase);
            Assert.IsTrue(store.ApplySettlement(SaveJson.Read(SaveJson.Write(store.LoadRun())).Settlement));
            Assert.IsTrue(store.ApplySettlement(settlement), "재시도는 런 ID로 멱등 처리");
            Assert.AreEqual(70, store.LoadMeta().MetaSoul);
            Assert.AreEqual(1, store.LoadMeta().Stats.FloorClearCount[0]);

            var second = RunWithClear("META-F1-B", 1);
            var secondSettlement = MetaProgression.CreateSettlement(second, store.LoadMeta());
            Assert.AreEqual(40, secondSettlement.MetaSoul, "첫 클리어 업적은 재지급되지 않는다");
            Assert.AreEqual(0, secondSettlement.NewAchievements.Count);
            Assert.IsTrue(store.ApplySettlement(secondSettlement));
            Assert.AreEqual(110, store.LoadMeta().MetaSoul);
            Assert.AreEqual(2, store.LoadMeta().Stats.FloorClearCount[0]);
        }

        [Test]
        public void ClassStartingRelics_ApplyCrystalBurnAbyssAndCandleRules()
        {
            var ctx = new BattleContext(9)
            {
                Player = new RuntimePlayer("P", 80, new RuntimeDeck(new RuntimeCard[0], new BattleRandom(9)))
            };
            ctx.Player.CurrentHP = 40;
            ctx.Relics.Add("REL_CORRUPT_CHALICE");
            ctx.Relics.Add("REL_ABYSS_HEART");
            RelicEffects.Attach(ctx);

            ctx.StartPlayerTurn();
            Assert.AreEqual(4, ctx.Player.CurrentCrystal, "기본 시작 Crystal 3 + 잔 효과 1");
            Assert.AreEqual(2, ctx.Player.Statuses.Stacks(StatusType.Burn));
            ctx.Relics.Add("REL_FORBIDDEN_CANDLE");
            Assert.IsFalse(ctx.Player.Statuses.Apply(StatusType.Poison, 1, ctx), "촛불은 첫 부정 상태 적용을 막는다");
            Assert.IsTrue(ctx.Player.Statuses.Apply(StatusType.Poison, 1, ctx), "한 번 쓴 뒤에는 적용된다");

            var source = new RuntimeMonster("A", "BEA_MON_001", 10, 10, 0, null);
            var target = new RuntimeEnemy("E", "TEST", 100, 0, 0, false);
            new DamageAction { Source = source, Target = target, BaseDamage = 10, IsAttack = true }.Execute(ctx);
            Assert.AreEqual(85, target.CurrentHP, "공격 10 × 1.5 = 15 피해");
        }

        [Test]
        public void CursedSkull_DrawsOneWhenAnAllyMonsterDies()
        {
            var random = new BattleRandom(3);
            var ctx = new BattleContext(3)
            {
                Player = new RuntimePlayer("P", 80, new RuntimeDeck(new[] { new RuntimeCard(1, "TEST", 0) }, random))
            };
            ctx.Relics.Add("REL_CURSED_SKULL");
            RelicEffects.Attach(ctx);
            var ally = new RuntimeMonster("A", "NEC_MON_001", 5, 1, 0, null);
            ctx.Queue.EnqueueMain(new DamageAction { Target = ally, BaseDamage = 5, IgnoreDefense = true });
            ctx.Queue.Process();
            Assert.AreEqual(1, ctx.Player.Deck.Hand.Count);
        }

        [TestCase("NEU_MON_001", 1, "REL_CURSED_SKULL", 0)]
        [TestCase("NEU_MON_001", 2, "REL_CURSED_SKULL", 0)]
        [TestCase("NEU_MON_007", 1, "REL_CURSED_SKULL", 0)]
        [TestCase("NEU_MON_007", 2, "REL_CURSED_SKULL", 0)]
        [TestCase("NEU_MON_001", 1, "REL_BOSS_5F", 1)]
        [TestCase("NEU_MON_001", 2, "REL_BOSS_5F", 1)]
        [TestCase("NEU_MON_007", 1, "REL_BOSS_5F", 1)]
        [TestCase("NEU_MON_007", 2, "REL_BOSS_5F", 1)]
        public void DeathDrawRelics_CannotRedrawSameTurnSacrifices(string cardId, int copies, string relic, int bonus)
        {
            var run = RunFlow.NewRun("SKULL", 3, "NEC", 80, Enumerable.Repeat(cardId, copies),
                new[] { relic }, mode: RunMode.FiveFloors);
            var ctx = new BattleContext(3) { Cards = StageOneCards.Create() };
            var cards = run.Deck.Select(c => ctx.Cards.Get(c.CardId).CreateCard(c.InstanceId, false)).ToArray();
            var deck = new RuntimeDeck(new RuntimeCard[0], ctx.Random);
            deck.AddToHand(cards[0]);
            ctx.Player = new RuntimePlayer("P", 80, deck);
            ctx.Relics.Add(relic);
            RelicEffects.Attach(ctx);
            ctx.BeginTurn();
            ctx.Player.ResetCrystalForTurn();

            for (int i = 0; i < cards.Length; i++)
            {
                // IMP-024A: 희생 Crystal(RD08-D06 제거)로 다음 골렘 비용을 내던 흐름이 없어져, 매 소환 전에 Crystal 3으로 맞춘다.
                ctx.Player.CurrentCrystal = 3;
                Assert.AreEqual(PlayResult.Ok, ctx.PlayCard(cards[i], null, SlotPosition.Front));
                ctx.Queue.Process();
                if (i + 1 < cards.Length)
                {
                    deck.AddToHand(cards[i + 1]);
                    deck.DiscardFromHand(cards[i + 1]);
                }
                var ally = (RuntimeMonster)ctx.Field.At(TeamType.Player, SlotPosition.Front);
                SacrificeTestSupport.SacrificeByEffect(ctx, ally); // 효과 희생 (RD08-S01·S11)
                // IMP-024A: 파편 +1·골렘 +3 희생 Crystal은 RD08-D06으로 제거 (기존 (i == 0 ? 4 : 5) + bonus).
                // 남는 것은 소환 비용과 턴 첫 사망 유물 보너스(첫 희생에만)뿐이다.
                Assert.AreEqual(3 - ctx.Cards.Get(cardId).Cost + (i == 0 ? bonus : 0), ctx.Player.CurrentCrystal);
                Assert.AreEqual(i == 0 ? 1 : 2, ctx.MetaSacrifices);
                Assert.That(deck.DiscardPile, Does.Contain(cards[i]));
                if (i + 1 < cards.Length) CollectionAssert.AreEqual(new[] { cards[i + 1] }, deck.Hand);
                else Assert.That(deck.Hand, Is.Empty);
            }

            Assert.AreEqual(PlayResult.NotInHand, ctx.PlayCard(cards[0], null, SlotPosition.Front));
            // BeginTurn 직후 PlayerPhase → FIX-011-01 중복 시작 거부. 라운드 경계로만 다음 턴.
            ctx.State = BattleState.TurnEnd;
            ctx.StartPlayerTurn();
            CollectionAssert.AreEquivalent(cards, deck.Hand, "다음 턴부터 다시 뽑을 수 있다.");

            ctx.EvaluateOutcome();
            RunBattle.Finish(run, ctx);
            RunFlow.Forfeit(run);
            var meta = MetaSaveDTO.New();
            meta.Stats.TotalSacrifice = 47;
            var settlement = MetaProgression.CreateSettlement(run, meta);
            Assert.AreEqual(copies, settlement.Stats.TotalSacrifice);
            Assert.That(settlement.NewAchievements, Does.Not.Contain("ACH_SACRIFICE_50"));
        }

        [TestCase(true, 4)]
        [TestCase(false, 3)]
        public void DespairShard_NormalDeathsDrawAndGrantCrystalOnlyOnTheFirst(bool owned, int expectedCrystal)
        {
            var ctx = new BattleContext(3) { Cards = StageOneCards.Create() };
            var deck = new RuntimeDeck(new RuntimeCard[0], ctx.Random);
            ctx.Player = new RuntimePlayer("P", 80, deck);
            if (owned) ctx.Relics.Add("REL_BOSS_5F");
            RelicEffects.Attach(ctx);

            ctx.StartPlayerTurn();
            KillAllyAndCheckDraw(1);
            KillAllyAndCheckDraw(3);
            // FIX-011-01: 진행 중 중복 StartPlayerTurn 거부 → TurnEnd 후 다음 턴 진입
            ctx.State = BattleState.TurnEnd;
            ctx.StartPlayerTurn();
            KillAllyAndCheckDraw(5);

            void KillAllyAndCheckDraw(int id)
            {
                var card = ctx.Cards.Get("NEU_MON_001").CreateCard(id, false);
                deck.AddToHand(card);
                Assert.AreEqual(PlayResult.Ok, ctx.PlayCard(card, null, SlotPosition.Front));
                ctx.Queue.Process();
                var ally = (RuntimeMonster)ctx.Field.At(TeamType.Player, SlotPosition.Front);
                var draw = ctx.Cards.Get("NEC_MON_001").CreateCard(id + 1, false);
                deck.PlaceOnTop(new[] { draw });
                ctx.Queue.EnqueueMain(new DamageAction { Target = ally, BaseDamage = 99, IsStatusTick = true });
                ctx.Queue.Process();
                Assert.AreEqual(owned ? CardZone.Hand : CardZone.DrawPile, draw.Zone);
                Assert.AreEqual(expectedCrystal, ctx.Player.CurrentCrystal);
            }
        }

        [Test]
        public void DespairShard_DeathDrawsStackWithSkullBrokenCrystalAndVoidEcho()
        {
            var ctx = new BattleContext(3) { Cards = StageOneCards.Create() };
            var deck = new RuntimeDeck(new RuntimeCard[0], ctx.Random);
            ctx.Player = new RuntimePlayer("P", 80, deck);
            ctx.Relics.AddRange(new[] { "REL_BOSS_5F", "REL_CURSED_SKULL", "REL_UNC_001", "REL_RARE_003" });
            RelicEffects.Attach(ctx);
            ctx.StartPlayerTurn();

            var shard = ctx.Cards.Get("NEU_MON_001").CreateCard(1, false);
            deck.AddToHand(shard);
            Assert.AreEqual(PlayResult.Ok, ctx.PlayCard(shard, null, SlotPosition.Front));
            ctx.Queue.Process();
            var draws = Enumerable.Range(2, 3).Select(id => ctx.Cards.Get("NEC_ACT_001").CreateCard(id, false)).ToArray();
            deck.PlaceOnTop(draws);
            var ally = (RuntimeMonster)ctx.Field.At(TeamType.Player, SlotPosition.Front);
            SacrificeTestSupport.SacrificeByEffect(ctx, ally); // 효과 희생 (RD08-S01·S11)

            CollectionAssert.AreEquivalent(draws, deck.Hand);
            Assert.AreEqual(CardZone.DiscardPile, shard.Zone);
            Assert.AreEqual(6, ctx.Player.CurrentCrystal, "기본 3 + 절망 1 + 공허 2. 공통 희생 Crystal 없음 (RD08-D06, 기존 7)");
        }

        [Test]
        public void DespairShard_FloorFiveEliteRewardWorksAfterResume()
        {
            var run = RunFlow.NewRun("DESPAIR-SHARD", 7, "NEC", 80, new[] { "NEU_MON_001" },
                new string[0], mode: RunMode.FiveFloors);
            for (int i = 0; i < 40; i++) RunFlow.CompleteNode(run);
            Assert.AreEqual("F5-N5", run.CurrentNodeId);
            var data = StageOneBattleSim.Loaded();
            var reward = RewardFlow.ForBattle(run, NodeKind.Elite, data);
            int index = reward.RelicChoices.IndexOf("REL_BOSS_5F");
            Assert.GreaterOrEqual(index, 0);
            Assert.IsTrue(RewardFlow.Confirm(run, reward, null, index));
            RunFlow.CompleteNode(run);
            RunFlow.CompleteNode(run);
            var restored = RunSave.Restore(SaveJson.Read(SaveJson.Write(RunSave.Capture(run, RunSavePhase.Map))));
            Assert.AreEqual("F5-N7", restored.CurrentNodeId);

            var battle = RunBattle.Start(restored, data);
            battle.StartPlayerTurn();
            var deck = battle.Player.Deck;
            Assert.AreEqual(PlayResult.Ok, battle.PlayCard(deck.Hand.Single(), null, SlotPosition.Front));
            battle.Queue.Process();
            var draw = data.Cards.Get("NEC_MON_001").CreateCard(2, false);
            deck.PlaceOnTop(new[] { draw });
            SacrificeTestSupport.SacrificeByEffect(battle, (RuntimeMonster)battle.Field.At(TeamType.Player, SlotPosition.Front));

            CollectionAssert.AreEqual(new[] { draw }, deck.Hand);
            Assert.AreEqual(4, battle.Player.CurrentCrystal, "공통 희생 Crystal 없음 (RD08-D06, 기존 5)");
        }

        [TestCase(true, 4, 5)]
        [TestCase(false, 3, 3)]
        public void VoidEcho_SharesDrawLimitAcrossTurnStartRelicAndCard(bool ownsEcho, int firstDraw, int limited)
        {
            var ctx = new BattleContext(3) { Cards = StageOneCards.Create() };
            var first = ctx.Cards.Get("NEC_ACT_001").CreateCard(1, false);
            var second = ctx.Cards.Get("NEC_ACT_001").CreateCard(2, false);
            var third = ctx.Cards.Get("NEC_ACT_001").CreateCard(3, false);
            var deck = new RuntimeDeck(new[] { first }, ctx.Random);
            ctx.Player = new RuntimePlayer("P", 80, deck);
            ctx.Relics.Add("REL_CURSED_SKULL");
            if (ownsEcho) ctx.Relics.Add("REL_RARE_003");
            RelicEffects.Attach(ctx);

            ctx.StartPlayerTurn();
            Assert.AreEqual(firstDraw, ctx.Player.CurrentCrystal);
            deck.PlaceOnTop(new[] { second });
            var shard = ctx.Cards.Get("NEU_MON_001").CreateCard(4, false);
            deck.AddToHand(shard);
            Assert.AreEqual(PlayResult.Ok, ctx.PlayCard(shard, null, SlotPosition.Front));
            ctx.Queue.Process();
            var monster = (RuntimeMonster)ctx.Field.At(TeamType.Player, SlotPosition.Front);
            SacrificeTestSupport.SacrificeByEffect(ctx, monster); // 효과 희생 (RD08-S01·S11)
            Assert.AreEqual(CardZone.Hand, second.Zone);
            Assert.AreEqual(limited, ctx.Player.CurrentCrystal, "두개골의 드로우 결과. 공통 희생 Crystal 없음 (RD08-D06, 기존 +1)");

            deck.PlaceOnTop(new[] { third });
            var opportunity = ctx.Cards.Get("NEU_ACT_001").CreateCard(5, false);
            deck.AddToHand(opportunity);
            Assert.AreEqual(PlayResult.Ok, ctx.PlayCard(opportunity, null));
            ctx.Queue.Process();
            Assert.AreEqual(CardZone.Hand, third.Zone);
            Assert.AreEqual(limited, ctx.Player.CurrentCrystal);
            Assert.IsTrue(ctx.ResolveDiscard(shard));

            deck.ExhaustFromHand(second);
            deck.ExhaustFromHand(third);
            deck.EndTurn();
            // FIX-011-01: 진행 중 StartPlayerTurn 거부 → TurnEnd 경계
            ctx.State = BattleState.TurnEnd;
            ctx.StartPlayerTurn();
            Assert.AreEqual(CardZone.Hand, first.Zone, "같은 인스턴스를 다음 턴에 다시 드로우");
            Assert.AreEqual(firstDraw, ctx.Player.CurrentCrystal);
        }

        [Test]
        public void VoidEcho_RequiresAnExhaustCardActuallyDrawnIntoHand()
        {
            var ctx = new BattleContext(3) { Cards = StageOneCards.Create() };
            var ethereal = ctx.Cards.Get("NEU_ACT_001").CreateCard(1, false);
            var deck = new RuntimeDeck(new[] { ethereal }, ctx.Random);
            ctx.Player = new RuntimePlayer("P", 80, deck);
            ctx.Relics.Add("REL_RARE_003");
            RelicEffects.Attach(ctx);

            ctx.StartPlayerTurn();
            Assert.AreEqual(CardZone.Hand, ethereal.Zone);
            Assert.AreEqual(3, ctx.Player.CurrentCrystal);
            var direct = ctx.Cards.Get("NEC_ACT_001").CreateCard(2, false);
            Assert.IsTrue(deck.AddToHand(direct));
            Assert.AreEqual(3, ctx.Player.CurrentCrystal);
            for (int id = 3; id <= 10; id++)
                Assert.IsTrue(deck.AddToHand(ctx.Cards.Get("NEC_MON_001").CreateCard(id, false)));

            var overflow = ctx.Cards.Get("NEC_ACT_001").CreateCard(11, false);
            deck.PlaceOnTop(new[] { overflow });
            Assert.IsEmpty(deck.Draw(1));
            Assert.AreEqual(CardZone.DiscardPile, overflow.Zone);
            Assert.AreEqual(3, ctx.Player.CurrentCrystal);
            deck.DiscardFromHand(ethereal);
            deck.PlaceOnTop(new[] { ctx.Cards.Get("NEC_ACT_001").CreateCard(12, false) });
            Assert.AreEqual(1, deck.Draw(1).Count);
            Assert.AreEqual(4, ctx.Player.CurrentCrystal);
        }

        [Test]
        public void VoidEcho_WorksInNextBattleAfterRunSaveRoundTrip()
        {
            var run = RunFlow.NewRun("VOID-ECHO", 3, "NEC", 80, new[] { "NEC_ACT_001" },
                new[] { "REL_RARE_003" }, mode: RunMode.FiveFloors);
            for (int i = 0; i < 36; i++) RunFlow.CompleteNode(run);
            var data = StageOneBattleSim.Loaded();
            var battle = RunBattle.Start(run, data);
            battle.StartPlayerTurn();
            Assert.AreEqual(4, battle.Player.CurrentCrystal);

            Assert.AreEqual(BattleOutcome.Victory, battle.EvaluateOutcome(80, 0));
            RunBattle.Finish(run, battle);
            RunFlow.CompleteNode(run);
            var restored = RunSave.Restore(SaveJson.Read(SaveJson.Write(RunSave.Capture(run, RunSavePhase.Map))));
            Assert.AreEqual("F5-N2", restored.CurrentNodeId);
            var next = RunBattle.Start(restored, data);
            next.StartPlayerTurn();
            Assert.AreEqual(4, next.Player.CurrentCrystal);
        }

        private static RunState RunWithClear(string id, int floor)
        {
            var run = RunFlow.NewRun(id, 11, "NEC", 80, new[] { "NEC_MON_001" }, new[] { "REL_BLOOD_CHALICE" }, mode: RunMode.FiveFloors);
            run.MetaProgress.ClearedFloors.Add(floor);
            run.Outcome = floor == 5 ? RunOutcome.Victory : RunOutcome.Defeat;
            return run;
        }

        private sealed class MemoryFiles : ISaveFileSystem
        {
            private readonly Dictionary<string, string> _files = new Dictionary<string, string>();
            public void CreateDirectory(string path) { }
            public bool Exists(string path) => _files.ContainsKey(path);
            public string ReadAllText(string path) => _files[path];
            public void WriteAllText(string path, string contents) => _files[path] = contents;
            public void Move(string source, string destination) { _files[destination] = _files[source]; _files.Remove(source); }
            public void Replace(string source, string destination) { _files[destination] = _files[source]; _files.Remove(source); }
            public void Delete(string path) => _files.Remove(path);
            public string[] GetFiles(string path, string pattern) => _files.Keys.Where(key => key.EndsWith(".tmp")).ToArray();
        }
    }
}
