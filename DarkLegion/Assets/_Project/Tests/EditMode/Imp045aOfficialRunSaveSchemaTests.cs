using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DarkLegion.Core;
using NUnit.Framework;

namespace DarkLegion.Tests
{
    [TestFixture]
    public sealed class Imp045aOfficialRunSaveSchemaTests
    {
        private OfficialProductCatalog _official;

        private sealed class FakePlayClock : IRunPlayClock
        {
            public long MonotonicMilliseconds { get; set; }
        }

        [OneTimeSetUp]
        public void OneTimeSetUp()
        {
            string dir = Path.Combine(RepoRoot(), "DarkLegion", "OfficialCatalog");
            _official = OfficialProductCatalog.LoadRequired(dir);
        }

        private static string RepoRoot()
        {
            var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
            while (dir != null)
            {
                if (Directory.Exists(Path.Combine(dir.FullName, "DarkLegion", "OfficialCatalog")))
                    return dir.FullName;
                dir = dir.Parent;
            }
            throw new InvalidOperationException("Repository root with DarkLegion/OfficialCatalog not found.");
        }

        private RunState CreateRichOfficialRun(long seed = 9007199254740993L)
        {
            var cfg = _official.Classes["NEC"];
            var run = new RunState(RunMode.FiveFloors)
            {
                RunId = "RUN-IMP045A-001",
                RngSeed = seed,
                StartClass = "NEC",
                Floor = 2,
                StageIndex = 5, // F2-N6 (Shop)
                MaxHp = OfficialClassStartConfig.OfficialStartHp,
                CurrentHp = 64,
                Gold = 145,
                StartCrystal = cfg.BaseCrystal,
                TutorialEnabled = true,
                TutorialCompleted = true
            };
            run.SyncMaxHpBaseline();
            run.InitializeMap();
            run.AttachOfficialCatalog(_official);

            // Start deck (includes duplicate CardIds with unique InstanceIds)
            foreach (string cardId in cfg.StartDeckCardIds)
                run.AddCard(cardId);
            // Extra fusion card
            run.AddCard(_official.OfficialCardIds[0], upgraded: false, fromFusion: true);

            // Relics
            Assert.IsTrue(run.TryAcquireRelic(
                RelicIds.NormalBoneCharm,
                RelicAcquireChannel.EliteReward,
                out _,
                out _,
                grantKey: "RUN-IMP045A-001:F1-N5:RELIC",
                catalog: _official.Relics,
                floorOverride: 1));
            run.RelicUsedThisRun[RelicIds.NormalBoneCharm] = true;
            run.RelicCounters[RelicIds.NormalBoneCharm] = 3;

            // NodeBuff & FloorDebuff & CID1 processed marker
            var buffInst = run.EnsureIdRegistry().IssueNodeBuff(new StaticContentId(StaticContentKind.NodeBuff, NodeBuffIds.AllyAtk));
            run.NodeBuffs.Add(new RunNodeBuff(
                buffInst,
                NodeBuffIds.AllyAtk,
                NodeBuffEffectKind.AllyAttackBonus,
                1,
                2,
                "F2-N3",
                2,
                run.NextNodeBuffAcquisitionOrder++));

            run.FloorDebuffs.Add(new RunFloorDebuff(
                run.NextFloorDebuffSequence++,
                run.RunId,
                "FD.CRUSADE_PRESSURE",
                2,
                FloorDebuffSourceKind.EliteBattle,
                "F2-N5:ELITE:CRUSADE",
                true,
                FloorDebuffEffectKind.BattleStartPlayerVulnerable,
                1));
            run.AppliedFloorDebuffSettlementKeys.Add("RUN-IMP045A-001:F1:FD.CRUSADE_PRESSURE:CID1-CLEANSED");

            run.AddTemporaryMaxHpModifier(new RunTemporaryMaxHpModifier(
                "MOD-TEMP-HP-1",
                5,
                2,
                buffInst));

            // Completion & Idempotency keys
            run.VisitedNodeIds.Add("F1-N1");
            run.VisitedNodeIds.Add("F2-N5");
            run.NodeEventIds["F1-N3"] = "EVT_DEVIL_PACT";
            run.CompletedNodeKeys.Add("RUN-IMP045A-001:F1-N1");
            run.MarkNodeProgressionCompleted("F1-N1");
            run.CompletedFloorTransitionKeys.Add("RUN-IMP045A-001:FloorTransition:1->2");
            run.MarkFloorHealApplied("RUN-IMP045A-001:FloorTransition:1->2");
            run.ConsumedRestNodeIds.Add("F1-N8");
            run.MarkRestCauseConfirmed("RUN-IMP045A-001:F1-N8:HEAL");
            run.MarkBattleRewardConfirmed("RUN-IMP045A-001:F2-N5:ELITE");
            run.MarkBattleExecutionConfirmed("B-001");
            run.MarkShopTransactionConfirmed("RUN-IMP045A-001:F2-N6:BUY:0");
            run.MarkShopRemovalUsedOnNode("F2-N6");
            run.RecordNodeEffectConfirmation("F1-N1", new NodeEffectConfirmation(
                run.RunId, 1, "F1-N1", "Battle:F1-N1:Reward", "BattleReward", "CONF:F1-N1"));

            // Confirmed candidates (D-04): FixedBattleReward, ShopVisit, RestSession, EventSession
            var rewardChoices = _official.OfficialCardIds.Take(3).ToArray();
            var fixedReward = new FixedBattleReward(
                "RUN-IMP045A-001:F2-N5:ELITE",
                run.RunId,
                2,
                "F2-N5",
                BattleRewardKind.Elite,
                isTopReward: false,
                gold: 24,
                victoryHealRequested: 3,
                cardChoices: rewardChoices,
                relicOfferId: RelicIds.NormalDrySpring,
                relicOfferStatus: RelicAcquireStatus.Ok,
                relicChannel: RelicAcquireChannel.EliteReward,
                battleExecutionId: "B-001")
            {
                Confirmed = true,
                ClaimedCardId = rewardChoices[0],
                ClaimedCardInstanceId = 1,
                VictoryHealApplied = new VictoryHealRecord(3, 3, 0)
            };
            run.RecordFixedBattleReward("F2-N5", fixedReward);

            var shopVisit = new OfficialShopVisit("SHOP-F2-N6", run.RunId, 2, "F2-N6")
            {
                Generation = 2,
                RefreshCount = 1,
                RemovalUsed = true,
                Closed = false,
                RelicSlotStatus = RelicAcquireStatus.Ok,
                NextBuffDurationSalt = 2,
                NextConfirmationGeneration = 3
            };
            shopVisit.MutableOffers.Add(new OfficialShopOffer("OFFER-0", "SHOP-F2-N6", 2, 0, OfficialShopItemKind.Card, _official.OfficialCardIds[1], OfficialShopPrices.Card, sold: true));
            shopVisit.MutableOffers.Add(new OfficialShopOffer("OFFER-3", "SHOP-F2-N6", 2, 3, OfficialShopItemKind.Relic, RelicIds.NormalOldMap, OfficialShopPrices.Relic, sold: false));
            shopVisit.MutableOffers.Add(new OfficialShopOffer("OFFER-4", "SHOP-F2-N6", 2, 4, OfficialShopItemKind.NodeBuff, NodeBuffIds.FirstCrystal, OfficialShopPrices.NodeBuff, sold: false));
            shopVisit._purchasedIds.Add(_official.OfficialCardIds[1]);
            run.RecordOfficialShopVisit("F2-N6", shopVisit);

            var restSession = new OfficialRestSession(
                "REST-F1-N8",
                run.RunId,
                1,
                "F1-N8",
                new[] { NodeBuffDefinition.OfficialAllyAtk, NodeBuffDefinition.OfficialFirstCrystal, NodeBuffDefinition.OfficialPlayerShield });
            restSession.MarkConsumed(OfficialRestChoiceKind.Heal, "RUN-IMP045A-001:F1-N8:HEAL");
            run.RecordOfficialRestSession("F1-N8", restSession);

            run.OfficialEvents = new OfficialEventBook { NextGeneration = 4 };
            run.OfficialEvents.Sessions["F1-N3"] = new OfficialEventSession
            {
                RunId = run.RunId,
                NodeId = "F1-N3",
                EventId = "EVT_DEVIL_PACT",
                Generation = 3,
                Resolved = true,
                DevilRelic = RelicIds.NormalThornRing,
                Option1Cards = new List<string> { _official.OfficialCardIds[2] },
                EncounterId = _official.Combat.Encounters[0].Id
            };

            // Advance several RNG streams to non-zero states
            run.EnsureRngStreams().Get(new RngStreamKey(RngStreamKind.Reward, 2, 4, 0)).Next(0, 100);
            run.EnsureRngStreams().Get(new RngStreamKey(RngStreamKind.Shop, 2, 5, 0)).Next(0, 50);

            // Statistics (D-03): closed segment + open segment (open segment must NOT leak)
            var clock = new FakePlayClock { MonotonicMilliseconds = 1000 };
            Assert.AreEqual(RunPlayTimeStatus.Ok, RunStatisticsFlow.BeginActivePlay(run, run.RunId, clock));
            clock.MonotonicMilliseconds = 13500;
            Assert.AreEqual(RunPlayTimeStatus.Ok, RunStatisticsFlow.EndActivePlay(run, run.RunId, clock)); // 12500ms closed
            // Open a new segment to prove it is excluded from serialization
            clock.MonotonicMilliseconds = 20000;
            Assert.AreEqual(RunPlayTimeStatus.Ok, RunStatisticsFlow.BeginActivePlay(run, run.RunId, clock));
            RunStatisticsFlow.RecordNodeEntered(run, run.RunId, "F2-N6");
            string bossId = _official.Combat.Enemies.First(e => e.Kind == OfficialEnemyKind.Boss).Id;
            run.Statistics.RestorePersistentState(
                12500L,
                new[] { "RUN-IMP045A-001|S1|E1", "RUN-IMP045A-001|S1|E2" },
                new[] { "RUN-IMP045A-001#B1" },
                new[] { "RUN-IMP045A-001:F1-N1", "RUN-IMP045A-001:F2-N6" },
                new[] { new RunBossKillRecord(bossId, 1, "RUN-IMP045A-001#B1") });

            return run;
        }

        [Test]
        public void RoundTrip_Version3_PreservesAllOfficialState_Map_Candidates_Stats_And_Rng()
        {
            var run = CreateRichOfficialRun();

            var dto = OfficialRunSave.Capture(run, OfficialRunSavePhase.ShopOpen);
            Assert.AreEqual(OfficialRunSave.CurrentVersion, dto.SaveVersion);
            Assert.AreEqual(3, dto.SaveVersion);
            Assert.AreEqual(RngStateSnapshot.CurrentVersion, dto.RngState.Version);
            Assert.AreEqual(1, dto.RngState.Version);

            string json = OfficialRunSave.ToJson(dto);
            // Legacy-only and battle mid-state keys must not appear in serialized v3 JSON
            Assert.That(json, Does.Not.Contain("\"UpgradeLevel\""));
            Assert.That(json, Does.Not.Contain("\"Consumables\""));
            Assert.That(json, Does.Not.Contain("\"MetaProgress\""));
            Assert.That(json, Does.Not.Contain("\"Hand\""));
            Assert.That(json, Does.Not.Contain("\"OfficialCatalog\""));

            Assert.IsTrue(OfficialRunSave.TryFromJson(json, out var parsed, out string parseError), parseError);
            Assert.IsTrue(OfficialRunSave.Validate(parsed, _official, out var valErrors), string.Join("; ", valErrors));
            Assert.IsTrue(OfficialRunSave.TryRestore(parsed, _official, out var restored, out var restoreErrors), string.Join("; ", restoreErrors));

            Assert.AreEqual(run.RunId, restored.RunId);
            Assert.AreEqual(run.RngSeed, restored.RngSeed); // > 2^53 exact Int64 preserved
            Assert.AreEqual(run.StartClass, restored.StartClass);
            Assert.AreEqual(run.Floor, restored.Floor);
            Assert.AreEqual(run.StageIndex, restored.StageIndex);
            Assert.AreEqual(run.CurrentNodeId, restored.CurrentNodeId);
            Assert.AreEqual(run.CurrentHp, restored.CurrentHp);
            Assert.AreEqual(run.MaxHp, restored.MaxHp);
            Assert.AreEqual(run.Gold, restored.Gold);
            Assert.AreSame(_official, restored.OfficialCatalog);

            // 45-node official map exact preservation
            Assert.IsNotNull(restored.Map);
            Assert.AreEqual(45, restored.Map.Nodes.Count);
            for (int f = 1; f <= RunMapLayout.FloorCount; f++)
                Assert.AreEqual(run.Map.MidRestPosition(f), restored.Map.MidRestPosition(f));

            // Deck with duplicate CardIds & distinct InstanceIds
            Assert.AreEqual(run.Deck.Count, restored.Deck.Count);
            Assert.AreEqual(run.NextCardInstanceId, restored.NextCardInstanceId);
            Assert.IsTrue(restored.Deck.GroupBy(c => c.CardId).Any(g => g.Count() > 1), "Expected multiple instances of same CardId");
            Assert.AreEqual(restored.Deck.Count, restored.Deck.Select(c => c.InstanceId).Distinct().Count());
            for (int i = 0; i < run.Deck.Count; i++)
            {
                Assert.AreEqual(run.Deck[i].InstanceId, restored.Deck[i].InstanceId);
                Assert.AreEqual(run.Deck[i].CardId, restored.Deck[i].CardId);
                Assert.AreEqual(run.Deck[i].FromFusion, restored.Deck[i].FromFusion);
                Assert.IsFalse(restored.Deck[i].Upgraded);
            }

            // Relics, NodeBuffs, FloorDebuffs, CID1 keys
            CollectionAssert.AreEqual(run.Relics, restored.Relics);
            Assert.AreEqual(run.OwnedRelicRecords.Count, restored.OwnedRelicRecords.Count);
            Assert.AreEqual(run.NodeBuffs.Count, restored.NodeBuffs.Count);
            Assert.AreEqual(run.FloorDebuffs.Count, restored.FloorDebuffs.Count);
            Assert.IsTrue(restored.AppliedFloorDebuffSettlementKeys.Contains("RUN-IMP045A-001:F1:FD.CRUSADE_PRESSURE:CID1-CLEANSED"));
            Assert.AreEqual(1, restored.TemporaryMaxHpModifiers.Count);

            // Confirmed candidates (D-04)
            Assert.IsTrue(restored.TryGetFixedBattleReward("F2-N5", out var rReward));
            Assert.AreEqual(3, rReward.CardChoices.Count);
            Assert.IsTrue(rReward.Confirmed);
            Assert.IsTrue(restored.TryGetOfficialShopVisit("F2-N6", out var rShop));
            Assert.AreEqual(3, rShop.Offers.Count);
            Assert.AreEqual(2, rShop.Generation);
            Assert.IsTrue(restored.TryGetOfficialRestSession("F1-N8", out var rRest));
            Assert.IsTrue(rRest.Consumed);
            Assert.AreEqual(OfficialRestChoiceKind.Heal, rRest.ConsumedChoice);
            Assert.IsNotNull(restored.OfficialEvents);
            Assert.IsTrue(restored.OfficialEvents.Sessions.ContainsKey("F1-N3"));

            // Statistics (D-03)
            Assert.AreEqual(12500L, restored.Statistics.ActivePlayMilliseconds);
            Assert.IsFalse(restored.Statistics.IsActivePlayOpen);
            Assert.AreEqual(2, restored.Statistics.EnemyKillCount);
            Assert.AreEqual(1, restored.Statistics.BossKills.Count);

            // Re-serializing restored run yields byte-for-byte identical JSON
            string json2 = OfficialRunSave.ToJson(OfficialRunSave.Capture(restored, OfficialRunSavePhase.ShopOpen));
            Assert.AreEqual(json, json2);
        }

        [Test]
        public void Determinism_CaptureSerializeValidateRestore_ConsumesZeroRng_AndMatchesFutureSequence()
        {
            var run = CreateRichOfficialRun(seed: 12345678901234567L);
            var beforeSnap = run.CaptureRngState();

            var dto = OfficialRunSave.Capture(run, OfficialRunSavePhase.Map);
            string json = OfficialRunSave.ToJson(dto);
            var parsed = OfficialRunSave.FromJson(json);
            Assert.IsTrue(OfficialRunSave.Validate(parsed, _official, out _));
            var restored = OfficialRunSave.Restore(parsed, _official);

            var afterSnap = run.CaptureRngState();
            var restoredSnap = restored.CaptureRngState();
            Assert.AreEqual(beforeSnap.ToJson(), afterSnap.ToJson(), "Capture/ToJson must consume 0 RNG");
            Assert.AreEqual(beforeSnap.ToJson(), restoredSnap.ToJson(), "Restore must consume 0 RNG");

            // Future RNG sequences on both existing and fresh streams must match 100%
            var rewardKey = new RngStreamKey(RngStreamKind.Reward, 2, 4, 0);
            var eventKey = new RngStreamKey(RngStreamKind.Event, 3, 2, 0);
            for (int i = 0; i < 20; i++)
            {
                Assert.AreEqual(
                    run.EnsureRngStreams().Get(rewardKey).Next(0, 10000),
                    restored.EnsureRngStreams().Get(rewardKey).Next(0, 10000));
                Assert.AreEqual(
                    run.EnsureRngStreams().Get(eventKey).Next(0, 10000),
                    restored.EnsureRngStreams().Get(eventKey).Next(0, 10000));
            }
        }

        [TestCase(0)]
        [TestCase(1)]
        [TestCase(2)]
        [TestCase(4)]
        [TestCase(99)]
        public void UnsupportedAndLegacySaveVersions_AreRejected_WithoutAutoConversion(int badVersion)
        {
            var dto = OfficialRunSave.Capture(CreateRichOfficialRun());
            string json = OfficialRunSave.ToJson(dto).Replace("\"SaveVersion\":3", $"\"SaveVersion\":{badVersion}");

            Assert.IsFalse(OfficialRunSave.TryFromJson(json, out var parsed, out string err));
            Assert.IsNull(parsed);
            Assert.That(err, Does.Contain("SaveVersion"));
            Assert.Throws<OfficialRunSaveFormatException>(() => OfficialRunSave.FromJson(json));
        }

        [Test]
        public void LegacyRunSaveJson_AndVersionSpoofedLegacyJson_AreRejected_WhileLegacyRunSaveStillWorks()
        {
            // Verify legacy RunSave v2 still works untouched (FIX-02)
            var legacyRun = new RunState(RunMode.FiveFloors)
            {
                RunId = "LEGACY-RUN-1",
                RngSeed = 42,
                StartClass = "NEC",
                MaxHp = 80,
                CurrentHp = 80
            };
            string legacyJson = SaveJson.Write(RunSave.Capture(legacyRun, RunSavePhase.Map));
            Assert.IsNotNull(SaveJson.Read(legacyJson));

            // Official v3 rejects legacy JSON directly
            Assert.IsFalse(OfficialRunSave.TryFromJson(legacyJson, out var parsed1, out _));
            Assert.IsNull(parsed1);

            // Official v3 also rejects legacy JSON even if SaveVersion is spoofed to 3
            string spoofed = legacyJson.Replace("\"SaveVersion\":2", "\"SaveVersion\":3");
            Assert.IsFalse(OfficialRunSave.TryFromJson(spoofed, out var parsed2, out _));
            Assert.IsNull(parsed2);
        }

        [TestCase("Hand", "[]")]
        [TestCase("DrawPile", "[]")]
        [TestCase("DiscardPile", "[]")]
        [TestCase("ExhaustPile", "[]")]
        [TestCase("Allies", "[]")]
        [TestCase("Enemies", "[]")]
        [TestCase("ActionQueue", "[]")]
        [TestCase("BattleEntities", "[]")]
        [TestCase("OfficialCatalog", "null")]
        [TestCase("Consumables", "[]")]
        [TestCase("MetaProgress", "{}")]
        [TestCase("FusionCharge", "0")]
        [TestCase("RareCardsUnlocked", "false")]
        public void ForbiddenBattleMidState_AndLegacyFields_AreRejected(string forbiddenKey, string valueLiteral)
        {
            string json = OfficialRunSave.ToJson(OfficialRunSave.Capture(CreateRichOfficialRun()));
            string tampered = json.Substring(0, json.Length - 1) + $",\"{forbiddenKey}\":{valueLiteral}}}";

            Assert.IsFalse(OfficialRunSave.TryFromJson(tampered, out var parsed, out string err));
            Assert.IsNull(parsed);
            Assert.That(err, Does.Contain(forbiddenKey));
        }

        [Test]
        public void LegacyCardUpgradeLevelField_IsRejected()
        {
            string json = OfficialRunSave.ToJson(OfficialRunSave.Capture(CreateRichOfficialRun()));
            string tampered = json.Replace("\"FromFusion\":false}", "\"FromFusion\":false,\"UpgradeLevel\":1}");

            Assert.IsFalse(OfficialRunSave.TryFromJson(tampered, out var parsed, out string err));
            Assert.IsNull(parsed);
            Assert.That(err, Does.Contain("UpgradeLevel"));
        }

        [Test]
        public void DuplicateJsonKeys_MissingFields_WrongTypes_AndTruncatedJson_AreRejected()
        {
            string json = OfficialRunSave.ToJson(OfficialRunSave.Capture(CreateRichOfficialRun()));

            // Duplicate JSON key
            string dupKey = json.Replace("\"Gold\":145", "\"Gold\":145,\"Gold\":999");
            Assert.IsFalse(OfficialRunSave.TryFromJson(dupKey, out _, out string dupErr));
            Assert.That(dupErr, Does.Contain("duplicate key"));

            // Missing required field
            string missing = json.Replace("\"Gold\":145,", "");
            Assert.IsFalse(OfficialRunSave.TryFromJson(missing, out _, out string missErr));
            Assert.That(missErr, Does.Contain("Gold"));

            // Wrong type (Gold as string)
            string wrongType = json.Replace("\"Gold\":145", "\"Gold\":\"145\"");
            Assert.IsFalse(OfficialRunSave.TryFromJson(wrongType, out _, out string typeErr));
            Assert.That(typeErr, Does.Contain("Gold"));

            // Truncated JSON
            string truncated = json.Substring(0, json.Length / 2);
            Assert.IsFalse(OfficialRunSave.TryFromJson(truncated, out _, out _));
        }

        [Test]
        public void InvalidOfficialDefinitionIds_AreRejected()
        {
            // NEU class rejected
            var dtoNeu = OfficialRunSave.Capture(CreateRichOfficialRun());
            dtoNeu.StartClass = "NEU";
            Assert.IsFalse(OfficialRunSave.Validate(dtoNeu, _official, out var errsNeu));
            Assert.IsTrue(errsNeu.Any(e => e.Contains("StartClass")));

            // Unknown CardId
            var dtoCard = OfficialRunSave.Capture(CreateRichOfficialRun());
            dtoCard.Deck[0].CardId = "NON_EXISTENT_CARD_999";
            Assert.IsFalse(OfficialRunSave.Validate(dtoCard, _official, out var errsCard));
            Assert.IsTrue(errsCard.Any(e => e.Contains("CardId")));

            // Unknown RelicId
            var dtoRelic = OfficialRunSave.Capture(CreateRichOfficialRun());
            dtoRelic.Relics.Add("FAKE_RELIC_999");
            Assert.IsFalse(OfficialRunSave.Validate(dtoRelic, _official, out var errsRelic));
            Assert.IsTrue(errsRelic.Any(e => e.Contains("Relics")));

            // Unknown NodeBuff
            var dtoBuff = OfficialRunSave.Capture(CreateRichOfficialRun());
            dtoBuff.NodeBuffs[0].DefinitionId = "NB.UNKNOWN";
            Assert.IsFalse(OfficialRunSave.Validate(dtoBuff, _official, out var errsBuff));
            Assert.IsTrue(errsBuff.Any(e => e.Contains("NodeBuffs")));

            // Unknown FloorDebuff
            var dtoDebuff = OfficialRunSave.Capture(CreateRichOfficialRun());
            dtoDebuff.FloorDebuffs[0].DefinitionId = "FD.UNKNOWN";
            Assert.IsFalse(OfficialRunSave.Validate(dtoDebuff, _official, out var errsDebuff));
            Assert.IsTrue(errsDebuff.Any(e => e.Contains("FloorDebuffs")));

            // Unknown BossDefinitionId in Statistics
            var dtoBoss = OfficialRunSave.Capture(CreateRichOfficialRun());
            dtoBoss.Statistics.BossKills[0].BossDefinitionId = "ENEMY.NOT_A_BOSS";
            Assert.IsFalse(OfficialRunSave.Validate(dtoBoss, _official, out var errsBoss));
            Assert.IsTrue(errsBoss.Any(e => e.Contains("BossDefinitionId")));
        }

        [Test]
        public void DuplicateCardInstanceId_AndNextInstanceIdContradiction_AreRejected()
        {
            var dtoDup = OfficialRunSave.Capture(CreateRichOfficialRun());
            dtoDup.Deck[1].InstanceId = dtoDup.Deck[0].InstanceId;
            Assert.IsFalse(OfficialRunSave.Validate(dtoDup, _official, out var errsDup));
            Assert.IsTrue(errsDup.Any(e => e.Contains("duplicate InstanceId")));

            var dtoNext = OfficialRunSave.Capture(CreateRichOfficialRun());
            dtoNext.NextCardInstanceId = dtoNext.Deck.Max(c => c.InstanceId); // must be strictly greater
            Assert.IsFalse(OfficialRunSave.Validate(dtoNext, _official, out var errsNext));
            Assert.IsTrue(errsNext.Any(e => e.Contains("NextCardInstanceId")));
        }

        [Test]
        public void MapAndNodeContradictions_AreRejected()
        {
            // CurrentNodeId mismatch
            var dtoNode = OfficialRunSave.Capture(CreateRichOfficialRun());
            dtoNode.Map.CurrentNodeId = "F1-N1";
            Assert.IsFalse(OfficialRunSave.Validate(dtoNode, _official, out var errsNode));
            Assert.IsTrue(errsNode.Any(e => e.Contains("CurrentNodeId")));

            // Invalid mid-rest position (e.g., floor 2 cannot have mid-rest at 6)
            var dtoMap = OfficialRunSave.Capture(CreateRichOfficialRun());
            dtoMap.Map.MidRestPositions[1] = 6;
            Assert.IsFalse(OfficialRunSave.Validate(dtoMap, _official, out var errsMap));
            Assert.IsTrue(errsMap.Any(e => e.Contains("MidRestPositions")));

            // FloorDebuff floor mismatch
            var dtoDebuffFloor = OfficialRunSave.Capture(CreateRichOfficialRun());
            dtoDebuffFloor.FloorDebuffs[0].Floor = 1; // run is on floor 2
            Assert.IsFalse(OfficialRunSave.Validate(dtoDebuffFloor, _official, out var errsDF));
            Assert.IsTrue(errsDF.Any(e => e.Contains("FloorDebuffs")));
        }

        [Test]
        public void InvalidRngState_AndSeedMismatch_AreRejected()
        {
            string json = OfficialRunSave.ToJson(OfficialRunSave.Capture(CreateRichOfficialRun(seed: 777L)));

            // RngStateVersion tampered to 2
            string badRngVer = json.Replace("\"RngStateVersion\":1", "\"RngStateVersion\":2");
            Assert.IsFalse(OfficialRunSave.TryFromJson(badRngVer, out _, out string verErr));
            Assert.That(verErr, Does.Contain("RngState"));

            // RngState.RunSeed tampered (caught by RngStateSnapshot derived seed check)
            string badStreamSeed = json.Replace("\"RunSeed\":777", "\"RunSeed\":888");
            Assert.IsFalse(OfficialRunSave.TryFromJson(badStreamSeed, out _, out string streamErr));
            Assert.That(streamErr, Does.Contain("RngState"));

            // Root RngSeed mismatch while RngState is internally valid (caught by OfficialRunSave)
            string badRootSeed = json.Replace("\"RngSeed\":777", "\"RngSeed\":888");
            Assert.IsFalse(OfficialRunSave.TryFromJson(badRootSeed, out _, out string rootErr));
            Assert.That(rootErr, Does.Contain("RunSeed"));
        }

        [Test]
        public void AtomicRestoreFailure_NeverMutatesExistingRunState_AndReturnsNull()
        {
            var existingRun = CreateRichOfficialRun();
            string beforeJson = OfficialRunSave.ToJson(OfficialRunSave.Capture(existingRun, OfficialRunSavePhase.ShopOpen));

            var invalidDto = OfficialRunSave.Capture(existingRun, OfficialRunSavePhase.ShopOpen);
            invalidDto.Deck[0].CardId = "INVALID_CARD_ATOMIC";

            Assert.IsFalse(OfficialRunSave.TryRestore(invalidDto, _official, out var restored, out var errors));
            Assert.IsNull(restored);
            Assert.IsNotEmpty(errors);
            Assert.Throws<OfficialRunSaveFormatException>(() => OfficialRunSave.Restore(invalidDto, _official));

            // Existing run is 100% untouched
            string afterJson = OfficialRunSave.ToJson(OfficialRunSave.Capture(existingRun, OfficialRunSavePhase.ShopOpen));
            Assert.AreEqual(beforeJson, afterJson);
        }

        [Test]
        public void RestoredRun_IdRegistryAndOfficialCatalog_ContinueCleanlyWithoutCollision()
        {
            var run = CreateRichOfficialRun();
            int nextBefore = run.NextCardInstanceId;

            var restored = OfficialRunSave.Restore(
                OfficialRunSave.FromJson(OfficialRunSave.ToJson(OfficialRunSave.Capture(run))),
                _official);

            var added = restored.AddCard(_official.OfficialCardIds[0]);
            Assert.AreEqual(nextBefore, added.InstanceId);
            Assert.AreEqual(nextBefore + 1, restored.NextCardInstanceId);
        }
    }
}
