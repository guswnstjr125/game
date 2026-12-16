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
            run.ContentFingerprint = _official.ContentFingerprint; // 공식 런 시작의 판본 귀속 (IMP-049A `01` D-106)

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
        public void RoundTrip_Version4_PreservesAllOfficialState_Map_Candidates_Stats_And_Rng()
        {
            var run = CreateRichOfficialRun();

            var dto = OfficialRunSave.Capture(run, OfficialRunSavePhase.ShopOpen);
            Assert.AreEqual(OfficialRunSave.CurrentVersion, dto.SaveVersion);
            Assert.AreEqual(4, dto.SaveVersion);
            Assert.AreEqual(_official.ContentFingerprint, dto.ContentFingerprint);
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

            var dto = OfficialRunSave.Capture(run, OfficialRunSavePhase.ShopOpen); // 현재 칸 F2-N6 상점 방문이 열려 있다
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
        [TestCase(3)]
        [TestCase(99)]
        public void UnsupportedAndLegacySaveVersions_AreRejected_WithoutAutoConversion(int badVersion)
        {
            var dto = OfficialRunSave.Capture(CreateRichOfficialRun(), OfficialRunSavePhase.ShopOpen);
            string json = OfficialRunSave.ToJson(dto).Replace("\"SaveVersion\":4", $"\"SaveVersion\":{badVersion}");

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

            // Official v4 also rejects legacy JSON even if SaveVersion is spoofed to 4
            string spoofed = legacyJson.Replace("\"SaveVersion\":2", "\"SaveVersion\":4");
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
            string json = OfficialRunSave.ToJson(OfficialRunSave.Capture(CreateRichOfficialRun(), OfficialRunSavePhase.ShopOpen));
            string tampered = json.Substring(0, json.Length - 1) + $",\"{forbiddenKey}\":{valueLiteral}}}";

            Assert.IsFalse(OfficialRunSave.TryFromJson(tampered, out var parsed, out string err));
            Assert.IsNull(parsed);
            Assert.That(err, Does.Contain(forbiddenKey));
        }

        [Test]
        public void LegacyCardUpgradeLevelField_IsRejected()
        {
            string json = OfficialRunSave.ToJson(OfficialRunSave.Capture(CreateRichOfficialRun(), OfficialRunSavePhase.ShopOpen));
            string tampered = json.Replace("\"FromFusion\":false}", "\"FromFusion\":false,\"UpgradeLevel\":1}");

            Assert.IsFalse(OfficialRunSave.TryFromJson(tampered, out var parsed, out string err));
            Assert.IsNull(parsed);
            Assert.That(err, Does.Contain("UpgradeLevel"));
        }

        [Test]
        public void DuplicateJsonKeys_MissingFields_WrongTypes_AndTruncatedJson_AreRejected()
        {
            string json = OfficialRunSave.ToJson(OfficialRunSave.Capture(CreateRichOfficialRun(), OfficialRunSavePhase.ShopOpen));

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
            var dtoNeu = OfficialRunSave.Capture(CreateRichOfficialRun(), OfficialRunSavePhase.ShopOpen);
            dtoNeu.StartClass = "NEU";
            Assert.IsFalse(OfficialRunSave.Validate(dtoNeu, _official, out var errsNeu));
            Assert.IsTrue(errsNeu.Any(e => e.Contains("StartClass")));

            // Unknown CardId
            var dtoCard = OfficialRunSave.Capture(CreateRichOfficialRun(), OfficialRunSavePhase.ShopOpen);
            dtoCard.Deck[0].CardId = "NON_EXISTENT_CARD_999";
            Assert.IsFalse(OfficialRunSave.Validate(dtoCard, _official, out var errsCard));
            Assert.IsTrue(errsCard.Any(e => e.Contains("CardId")));

            // Unknown RelicId
            var dtoRelic = OfficialRunSave.Capture(CreateRichOfficialRun(), OfficialRunSavePhase.ShopOpen);
            dtoRelic.Relics.Add("FAKE_RELIC_999");
            Assert.IsFalse(OfficialRunSave.Validate(dtoRelic, _official, out var errsRelic));
            Assert.IsTrue(errsRelic.Any(e => e.Contains("Relics")));

            // Unknown NodeBuff
            var dtoBuff = OfficialRunSave.Capture(CreateRichOfficialRun(), OfficialRunSavePhase.ShopOpen);
            dtoBuff.NodeBuffs[0].DefinitionId = "NB.UNKNOWN";
            Assert.IsFalse(OfficialRunSave.Validate(dtoBuff, _official, out var errsBuff));
            Assert.IsTrue(errsBuff.Any(e => e.Contains("NodeBuffs")));

            // Unknown FloorDebuff
            var dtoDebuff = OfficialRunSave.Capture(CreateRichOfficialRun(), OfficialRunSavePhase.ShopOpen);
            dtoDebuff.FloorDebuffs[0].DefinitionId = "FD.UNKNOWN";
            Assert.IsFalse(OfficialRunSave.Validate(dtoDebuff, _official, out var errsDebuff));
            Assert.IsTrue(errsDebuff.Any(e => e.Contains("FloorDebuffs")));

            // Unknown BossDefinitionId in Statistics
            var dtoBoss = OfficialRunSave.Capture(CreateRichOfficialRun(), OfficialRunSavePhase.ShopOpen);
            dtoBoss.Statistics.BossKills[0].BossDefinitionId = "ENEMY.NOT_A_BOSS";
            Assert.IsFalse(OfficialRunSave.Validate(dtoBoss, _official, out var errsBoss));
            Assert.IsTrue(errsBoss.Any(e => e.Contains("BossDefinitionId")));
        }

        [Test]
        public void DuplicateCardInstanceId_AndNextInstanceIdContradiction_AreRejected()
        {
            var dtoDup = OfficialRunSave.Capture(CreateRichOfficialRun(), OfficialRunSavePhase.ShopOpen);
            dtoDup.Deck[1].InstanceId = dtoDup.Deck[0].InstanceId;
            Assert.IsFalse(OfficialRunSave.Validate(dtoDup, _official, out var errsDup));
            Assert.IsTrue(errsDup.Any(e => e.Contains("duplicate InstanceId")));

            var dtoNext = OfficialRunSave.Capture(CreateRichOfficialRun(), OfficialRunSavePhase.ShopOpen);
            dtoNext.NextCardInstanceId = dtoNext.Deck.Max(c => c.InstanceId); // must be strictly greater
            Assert.IsFalse(OfficialRunSave.Validate(dtoNext, _official, out var errsNext));
            Assert.IsTrue(errsNext.Any(e => e.Contains("NextCardInstanceId")));
        }

        [Test]
        public void MapAndNodeContradictions_AreRejected()
        {
            // CurrentNodeId mismatch
            var dtoNode = OfficialRunSave.Capture(CreateRichOfficialRun(), OfficialRunSavePhase.ShopOpen);
            dtoNode.Map.CurrentNodeId = "F1-N1";
            Assert.IsFalse(OfficialRunSave.Validate(dtoNode, _official, out var errsNode));
            Assert.IsTrue(errsNode.Any(e => e.Contains("CurrentNodeId")));

            // Invalid mid-rest position (e.g., floor 2 cannot have mid-rest at 6)
            var dtoMap = OfficialRunSave.Capture(CreateRichOfficialRun(), OfficialRunSavePhase.ShopOpen);
            dtoMap.Map.MidRestPositions[1] = 6;
            Assert.IsFalse(OfficialRunSave.Validate(dtoMap, _official, out var errsMap));
            Assert.IsTrue(errsMap.Any(e => e.Contains("MidRestPositions")));

            // FloorDebuff floor mismatch
            var dtoDebuffFloor = OfficialRunSave.Capture(CreateRichOfficialRun(), OfficialRunSavePhase.ShopOpen);
            dtoDebuffFloor.FloorDebuffs[0].Floor = 1; // run is on floor 2
            Assert.IsFalse(OfficialRunSave.Validate(dtoDebuffFloor, _official, out var errsDF));
            Assert.IsTrue(errsDF.Any(e => e.Contains("FloorDebuffs")));
        }

        [Test]
        public void InvalidRngState_AndSeedMismatch_AreRejected()
        {
            string json = OfficialRunSave.ToJson(OfficialRunSave.Capture(CreateRichOfficialRun(seed: 777L), OfficialRunSavePhase.ShopOpen));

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
                OfficialRunSave.FromJson(OfficialRunSave.ToJson(OfficialRunSave.Capture(run, OfficialRunSavePhase.ShopOpen))),
                _official);

            var added = restored.AddCard(_official.OfficialCardIds[0]);
            Assert.AreEqual(nextBefore, added.InstanceId);
            Assert.AreEqual(nextBefore + 1, restored.NextCardInstanceId);
        }

        // =========================================================================
        // FIX-01 (PM 승인 A안): F-01~04, A-01, A-02, REV-01
        // =========================================================================

        private static RunStartProfile UnlockedAllProfile()
        {
            var meta = new MetaSaveDTO();
            meta.UnlockedClasses.Add("NEC");
            meta.UnlockedClasses.Add("ELE");
            meta.UnlockedClasses.Add("BEA");
            meta.UnlockedClasses.Add("HOL");
            return RunStartProfile.FromMeta(meta);
        }

        private RunState StartOfficialRun(string runId, long seed)
        {
            var start = _official.TryStartOfficialRun(runId, seed, "NEC", UnlockedAllProfile());
            Assert.IsTrue(start.Started, "official run start");
            return start.Run;
        }

        /// <summary>1층에서 노드 버프를 얻은 뒤 1→2층 이동으로 버프가 제거(은퇴)된 공식 런. 현재 칸은 F2-N1(전투 진입 전).</summary>
        private RunState CreateRunWithRetiredNodeBuff(string runId = "RUN-IMP045A-F01", long seed = 4501L)
        {
            var run = StartOfficialRun(runId, seed);
            Assert.IsTrue(RunPersistentEffects.TryAcquireNodeBuff(
                run, NodeBuffIds.AllyAtk, run.EnsureRngStreams().Get(RngStreamKey.ForReward(1, 0)), out var buff, out _));
            Assert.AreEqual(1, buff.InstanceId.Sequence);
            Assert.IsTrue(RunPersistentEffects.ProcessFloorTransition(run, 1, 2));
            run.Floor = 2;
            run.StageIndex = 0;
            Assert.AreEqual(0, run.NodeBuffs.Count, "층 이동으로 노드 버프가 제거된다");
            return run;
        }

        private RunState RoundTrip(RunState run, OfficialRunSavePhase phase)
        {
            string json = OfficialRunSave.ToJson(OfficialRunSave.Capture(run, phase));
            return OfficialRunSave.Restore(OfficialRunSave.FromJson(json), _official);
        }

        private static void AssertRejected(OfficialRunSaveDTO dto, OfficialProductCatalog official, string expectedFragment)
        {
            Assert.IsFalse(OfficialRunSave.Validate(dto, official, out var errors), "expected rejection: " + expectedFragment);
            Assert.IsTrue(errors.Any(e => e.Contains(expectedFragment)), expectedFragment + " not in: " + string.Join("; ", errors));
            Assert.IsFalse(OfficialRunSave.TryRestore(dto, official, out var restored, out _));
            Assert.IsNull(restored);
        }

        private static void AssertAccepted(OfficialRunSaveDTO dto, OfficialProductCatalog official)
        {
            Assert.IsTrue(OfficialRunSave.Validate(dto, official, out var errors), string.Join("; ", errors));
            Assert.IsTrue(OfficialRunSave.TryRestore(dto, official, out var restored, out var restoreErrors), string.Join("; ", restoreErrors));
            Assert.IsNotNull(restored);
        }

        private static OfficialRunInstanceRecordDTO FindRecord(OfficialRunSaveDTO dto, RunInstanceKind kind, int sequence) =>
            dto.IdRegistry.Records.Single(r => r.Kind == kind && r.Sequence == sequence);

        [Test]
        public void F01_NodeBuffRetiredByFloorTransition_IsNeverReissuedAfterRestore()
        {
            var run = CreateRunWithRetiredNodeBuff();
            var dto = OfficialRunSave.Capture(run, OfficialRunSavePhase.Map);
            Assert.AreEqual(2, dto.IdRegistry.NextNodeBuffSequence);
            Assert.IsTrue(FindRecord(dto, RunInstanceKind.NodeBuff, 1).Retired, "은퇴 기록이 저장된다");

            var restored = OfficialRunSave.Restore(OfficialRunSave.FromJson(OfficialRunSave.ToJson(dto)), _official);
            Assert.AreEqual(2, restored.IdRegistry.NextNodeBuffSequence);
            var oldId = new RunInstanceId(restored.IdRegistry.RunId, RunInstanceKind.NodeBuff, 1);
            Assert.IsTrue(restored.IdRegistry.TryGetRecord(oldId, out var oldRecord));
            Assert.IsTrue(oldRecord.Retired);
            Assert.AreEqual(IdValidationError.RetiredOrRemoved, restored.IdRegistry.Validate(oldId).Error);

            Assert.IsTrue(RunPersistentEffects.TryAcquireNodeBuff(
                restored, NodeBuffIds.FirstCrystal, restored.EnsureRngStreams().Get(RngStreamKey.ForReward(2, 0)), out var after, out _));
            Assert.AreEqual(2, after.InstanceId.Sequence, "이전 번호 1을 다시 발급하지 않는다");
            Assert.IsTrue(RunPersistentEffects.TryAcquireNodeBuff(
                run, NodeBuffIds.FirstCrystal, run.EnsureRngStreams().Get(RngStreamKey.ForReward(2, 0)), out var original, out _));
            Assert.AreEqual(original.InstanceId, after.InstanceId, "저장하지 않은 런과 같은 번호를 발급한다");
        }

        [Test]
        public void F01_RelicNodeBuffAndCardIssueState_RoundTrip_WithDeckOrderAndRecords()
        {
            var run = CreateRichOfficialRun();
            var restored = RoundTrip(run, OfficialRunSavePhase.ShopOpen);

            var a = run.IdRegistry;
            var b = restored.IdRegistry;
            Assert.AreEqual(a.NextCardSequence, b.NextCardSequence);
            Assert.AreEqual(a.NextRelicSequence, b.NextRelicSequence);
            Assert.AreEqual(a.NextNodeBuffSequence, b.NextNodeBuffSequence);
            Assert.AreEqual(a.NextMapNodeSequence, b.NextMapNodeSequence);
            Assert.AreEqual(a.NextBattleSessionSequence, b.NextBattleSessionSequence);
            CollectionAssert.AreEquivalent(
                a.SnapshotRecords().Select(r => r.Id + "|" + r.DefinitionId + "|" + r.Retired).ToList(),
                b.SnapshotRecords().Select(r => r.Id + "|" + r.DefinitionId + "|" + r.Retired).ToList());
            CollectionAssert.AreEqual(run.Deck.Select(c => c.InstanceId).ToList(), restored.Deck.Select(c => c.InstanceId).ToList());
            Assert.AreEqual(run.OwnedRelicRecords[0].InstanceId, restored.OwnedRelicRecords[0].InstanceId);
            Assert.AreEqual(run.NodeBuffs[0].InstanceId, restored.NodeBuffs[0].InstanceId);

            var relicDef = new StaticContentId(StaticContentKind.Relic, RelicIds.NormalOldMap);
            Assert.AreEqual(a.IssueRelic(relicDef), b.IssueRelic(relicDef), "다음 유물 번호가 같다");
            var buffDef = new StaticContentId(StaticContentKind.NodeBuff, NodeBuffIds.PlayerShield);
            Assert.AreEqual(a.IssueNodeBuff(buffDef), b.IssueNodeBuff(buffDef), "다음 노드 버프 번호가 같다");
        }

        [Test]
        public void F01_RegistryCounterShrink_Duplicates_AndLiveReferenceMismatch_AreRejected()
        {
            OfficialRunSaveDTO Fresh() => OfficialRunSave.Capture(CreateRunWithRetiredNodeBuff(), OfficialRunSavePhase.Map);

            var shrink = Fresh();
            shrink.IdRegistry.NextNodeBuffSequence = 1; // 은퇴 기록 #1과 충돌
            AssertRejected(shrink, _official, "IdRegistry");

            var dup = Fresh();
            dup.IdRegistry.Records.Add(new OfficialRunInstanceRecordDTO { Kind = RunInstanceKind.NodeBuff, Sequence = 1, DefinitionId = NodeBuffIds.AllyAtk, Retired = true });
            AssertRejected(dup, _official, "duplicate");

            var missingLive = Fresh();
            missingLive.IdRegistry.Records.Remove(FindRecord(missingLive, RunInstanceKind.Card, missingLive.Deck[0].InstanceId));
            AssertRejected(missingLive, _official, "Deck[0]");

            var retiredLive = Fresh();
            FindRecord(retiredLive, RunInstanceKind.Card, retiredLive.Deck[0].InstanceId).Retired = true;
            AssertRejected(retiredLive, _official, "Deck[0]");

            var wrongDef = Fresh();
            FindRecord(wrongDef, RunInstanceKind.Card, wrongDef.Deck[0].InstanceId).DefinitionId =
                _official.OfficialCardIds.First(id => id != wrongDef.Deck[0].CardId);
            AssertRejected(wrongDef, _official, "Deck[0]");

            var orphan = Fresh();
            FindRecord(orphan, RunInstanceKind.NodeBuff, 1).Retired = false; // 살아 있는 버프가 없는데 활성 기록
            AssertRejected(orphan, _official, "IdRegistry.Records");

            var cardBehind = Fresh();
            cardBehind.IdRegistry.NextCardSequence = cardBehind.NextCardInstanceId - 1;
            AssertRejected(cardBehind, _official, "IdRegistry");

            var missingRegistry = Fresh();
            missingRegistry.IdRegistry = null;
            AssertRejected(missingRegistry, _official, "IdRegistry");
        }

        [Test]
        public void F02_AllSevenPhases_AcceptNormalCheckpointStates()
        {
            // ShopOpen: 현재 칸 F2-N6 상점 방문이 열려 있다. 과거 칸의 확정 보상·소비 휴식·해결 이벤트는 활성 후보가 아니다.
            AssertAccepted(OfficialRunSave.Capture(CreateRichOfficialRun(), OfficialRunSavePhase.ShopOpen), _official);

            // Map: 상점 거래·나가기 완료 뒤 (보상·상점·휴식 완료 후 체크포인트)
            var closedShop = CreateRichOfficialRun();
            Assert.IsTrue(closedShop.TryGetOfficialShopVisit("F2-N6", out var visit));
            visit.Closed = true;
            AssertAccepted(OfficialRunSave.Capture(closedShop, OfficialRunSavePhase.Map), _official);

            // Map: 층 이동 직후 다음 칸 진입 전
            AssertAccepted(OfficialRunSave.Capture(CreateRunWithRetiredNodeBuff(), OfficialRunSavePhase.Map), _official);

            // BattleEntry: 일반 전투 칸 진입 (F2-N1)
            AssertAccepted(OfficialRunSave.Capture(CreateRunWithRetiredNodeBuff(), OfficialRunSavePhase.BattleEntry), _official);

            // RewardPending: 엘리트 승리 뒤 보상 공개, 미확정
            var reward = OfficialRunSave.Capture(CreateRichOfficialRun(), OfficialRunSavePhase.RewardPending);
            MoveTo(reward, 2, 5);
            var r = reward.FixedBattleRewards.Single(x => x.NodeId == "F2-N5");
            r.Confirmed = false;
            r.ClaimedCardId = null;
            r.ClaimedCardInstanceId = null;
            r.VictoryHealAppliedRequested = r.VictoryHealAppliedActual = r.VictoryHealAppliedOverheal = null;
            AssertAccepted(reward, _official);

            // EventPending: 이벤트 칸 미해결 선택
            var evt = OfficialRunSave.Capture(CreateRichOfficialRun(), OfficialRunSavePhase.EventPending);
            string eventNode = MoveToEventNode(evt);
            AddEventSession(evt, eventNode, battlePending: false);
            AssertAccepted(evt, _official);

            // BattleEntry: 이벤트에서 생긴 강제 전투 (BattlePending + 강제 전투 표식)
            var forced = OfficialRunSave.Capture(CreateRichOfficialRun(), OfficialRunSavePhase.BattleEntry);
            string forcedNode = MoveToEventNode(forced);
            AddEventSession(forced, forcedNode, battlePending: true);
            forced.PendingForcedBattleNodeKeys.Add(forced.RunId + ":" + forcedNode);
            AssertAccepted(forced, _official);

            // RewardPending: 강제 이벤트 전투 승리 뒤 보상 공개 (이벤트 세션은 아직 미해결)
            var forcedReward = OfficialRunSave.Capture(CreateRichOfficialRun(), OfficialRunSavePhase.RewardPending);
            string frNode = MoveToEventNode(forcedReward);
            AddEventSession(forcedReward, frNode, battlePending: true);
            forcedReward.PendingForcedBattleNodeKeys.Add(forcedReward.RunId + ":" + frNode); // 보상 확정 전까지 강제 전투 표식 유지 (BattleRewards)
            forcedReward.FixedBattleRewards.Add(new OfficialFixedBattleRewardDTO
            {
                RewardKey = forcedReward.RunId + ":" + frNode + ":EVENT",
                Floor = 2,
                NodeId = frNode,
                Kind = BattleRewardKind.SpecialEventBattle,
                EventId = "EVT_SOUL_PRISON",
                BattleExecutionId = frNode + ":ENC.F2.N3:1",
                Gold = 0,
                CardChoices = _official.OfficialCardIds.Take(3).ToList(),
                RelicOfferStatus = RelicAcquireStatus.Ok,
                RelicChannel = RelicAcquireChannel.Event
            });
            AssertAccepted(forcedReward, _official);

            // RestPending: 중간 휴식 칸 미소비
            var rest = OfficialRunSave.Capture(CreateRichOfficialRun(), OfficialRunSavePhase.RestPending);
            int restPos = rest.Map.MidRestPositions[1];
            MoveTo(rest, 2, restPos);
            rest.RestSessions.Add(new OfficialRestSessionDTO
            {
                SessionId = "REST-F2-N" + restPos,
                Floor = 2,
                NodeId = "F2-N" + restPos,
                BuffCandidateIds = new List<string> { NodeBuffIds.AllyAtk, NodeBuffIds.FirstCrystal, NodeBuffIds.PlayerShield },
                Consumed = false
            });
            AssertAccepted(rest, _official);

            // SettlementPending: 공식 패배 종료 확정 뒤
            AssertAccepted(OfficialRunSave.Capture(CreateEndedRichRun(), OfficialRunSavePhase.SettlementPending), _official);
        }

        [Test]
        public void F02_PhaseContradictions_AreRejected()
        {
            OfficialRunSaveDTO Shop(OfficialRunSavePhase phase) => OfficialRunSave.Capture(CreateRichOfficialRun(), phase);

            AssertRejected(Shop(OfficialRunSavePhase.Map), _official, "Phase");          // 열린 상점 방문을 Map으로
            AssertRejected(Shop(OfficialRunSavePhase.RewardPending), _official, "Phase"); // 미확정 보상 없음
            AssertRejected(Shop(OfficialRunSavePhase.EventPending), _official, "Phase");  // 이벤트 칸 아님
            AssertRejected(Shop(OfficialRunSavePhase.RestPending), _official, "Phase");   // 휴식 칸 아님
            AssertRejected(Shop(OfficialRunSavePhase.BattleEntry), _official, "Phase");   // 전투 칸 아님
            AssertRejected(Shop(OfficialRunSavePhase.SettlementPending), _official, "Phase"); // 진행 중 런

            var endedAsMap = OfficialRunSave.Capture(CreateEndedRichRun(), OfficialRunSavePhase.Map);
            AssertRejected(endedAsMap, _official, "Phase");

            var forcedAsEvent = OfficialRunSave.Capture(CreateRichOfficialRun(), OfficialRunSavePhase.EventPending);
            string node = MoveToEventNode(forcedAsEvent);
            AddEventSession(forcedAsEvent, node, battlePending: true);
            forcedAsEvent.PendingForcedBattleNodeKeys.Add(forcedAsEvent.RunId + ":" + node);
            AssertRejected(forcedAsEvent, _official, "Phase");

            var completedBattle = OfficialRunSave.Capture(CreateRunWithRetiredNodeBuff(), OfficialRunSavePhase.BattleEntry);
            completedBattle.CompletedNodeProgressionKeys.Add(completedBattle.RunId + ":F2-N1");
            AssertRejected(completedBattle, _official, "Phase");
        }

        [Test]
        public void F02_PhaseCrossValidation_DoesNotRerollCandidatesOrConsumeRng()
        {
            var run = CreateRichOfficialRun();
            string rngBefore = run.CaptureRngState().ToJson();
            var dto = OfficialRunSave.Capture(run, OfficialRunSavePhase.ShopOpen);
            Assert.IsTrue(OfficialRunSave.Validate(dto, _official, out _));
            var restored = OfficialRunSave.Restore(dto, _official);
            Assert.AreEqual(rngBefore, run.CaptureRngState().ToJson());
            Assert.AreEqual(rngBefore, restored.CaptureRngState().ToJson());
            Assert.IsTrue(restored.TryGetOfficialShopVisit("F2-N6", out var v));
            CollectionAssert.AreEqual(
                dto.ShopVisits.Single().Offers.Select(o => o.OfferId + o.DefinitionId + o.Sold).ToList(),
                v.Offers.Select(o => o.OfferId + o.DefinitionId + o.Sold).ToList());
        }

        private static void MoveTo(OfficialRunSaveDTO dto, int floor, int node)
        {
            dto.Floor = floor;
            dto.StageIndex = node - 1;
            dto.Map.CurrentNodeId = RunState.NodeId(floor, node);
        }

        private static string MoveToEventNode(OfficialRunSaveDTO dto)
        {
            int eventPos = dto.Map.MidRestPositions[1] == 3 ? 4 : 3;
            MoveTo(dto, 2, eventPos);
            string nodeId = "F2-N" + eventPos;
            dto.Map.NodeEventIds[nodeId] = "EVT_SOUL_PRISON";
            return nodeId;
        }

        private void AddEventSession(OfficialRunSaveDTO dto, string nodeId, bool battlePending)
        {
            dto.EventSessions.Add(new OfficialEventSessionDTO
            {
                NodeId = nodeId,
                EventId = "EVT_SOUL_PRISON",
                Generation = 1,
                Resolved = false,
                BranchRolled = battlePending,
                BranchBattle = battlePending,
                BattlePending = battlePending,
                EncounterId = battlePending ? "ENC.F2.N3" : null,
                BattleExecutionId = battlePending ? nodeId + ":ENC.F2.N3:1" : null,
                VictoryCards = battlePending ? _official.OfficialCardIds.Take(3).ToList() : new List<string>()
            });
        }

        [Test]
        public void F03_ShopSealUse_SurvivesSaveRestore_AndSameVisitRefreshIsRejected()
        {
            var run = StartOfficialRun("RUN-IMP045A-F03", 4503L);
            run.Floor = 2;
            run.StageIndex = 5;
            run.Gold = 200;
            if (!run.HasRelic(RelicIds.NormalShopSeal))
                Assert.IsTrue(run.TryAcquireRelic(RelicIds.NormalShopSeal, RelicAcquireChannel.Event, out _, out _, "TEST:F03:N08", _official.Relics, 1));
            Assert.IsTrue(OfficialShopFlow.TryEnterOrGetVisit(run, run.RunId, "F2-N6", _official.RewardCards, _official.Relics, out var visit, out _));

            // 미사용 상태 왕복: 복원 뒤 무료 갱신 1회 가능
            var unused = RoundTrip(run, OfficialRunSavePhase.ShopOpen);
            Assert.IsNull(OfficialRunSave.Capture(run, OfficialRunSavePhase.ShopOpen).ShopSealUsedNodeId);
            Assert.IsTrue(OfficialRelicEffects.ShopSealMakesRefreshFree(unused));

            Assert.IsTrue(OfficialShopFlow.TryRefresh(run, run.RunId, "F2-N6", visit.VisitId, visit.Generation, _official.RewardCards, _official.Relics, out _, out var st));
            Assert.AreEqual(OfficialShopStatus.Ok, st);
            Assert.AreEqual("F2-N6", run.ShopSealUsedNodeId);

            var dto = OfficialRunSave.Capture(run, OfficialRunSavePhase.ShopOpen);
            Assert.AreEqual("F2-N6", dto.ShopSealUsedNodeId);
            string json = OfficialRunSave.ToJson(dto);
            Assert.That(json, Does.Contain("\"ShopSealUsedNodeId\":\"F2-N6\""));
            var restored = OfficialRunSave.Restore(OfficialRunSave.FromJson(json), _official);
            Assert.AreEqual("F2-N6", restored.ShopSealUsedNodeId);
            Assert.IsFalse(OfficialRelicEffects.ShopSealMakesRefreshFree(restored));

            Assert.IsTrue(restored.TryGetOfficialShopVisit("F2-N6", out var rv));
            int goldBefore = restored.Gold;
            Assert.IsFalse(OfficialShopFlow.TryRefresh(restored, restored.RunId, "F2-N6", rv.VisitId, rv.Generation, _official.RewardCards, _official.Relics, out _, out var again));
            Assert.AreEqual(OfficialShopStatus.RefreshLimitReached, again);
            Assert.AreEqual(goldBefore, restored.Gold);
        }

        [Test]
        public void F03_InvalidShopSealNodeReference_IsRejected()
        {
            var run = StartOfficialRun("RUN-IMP045A-F03B", 4504L);
            run.Floor = 2;
            run.StageIndex = 5;
            if (!run.HasRelic(RelicIds.NormalShopSeal))
                Assert.IsTrue(run.TryAcquireRelic(RelicIds.NormalShopSeal, RelicAcquireChannel.Event, out _, out _, "TEST:F03B:N08", _official.Relics, 1));
            Assert.IsTrue(OfficialShopFlow.TryEnterOrGetVisit(run, run.RunId, "F2-N6", _official.RewardCards, _official.Relics, out var visit, out _));
            Assert.IsTrue(OfficialShopFlow.TryRefresh(run, run.RunId, "F2-N6", visit.VisitId, visit.Generation, _official.RewardCards, _official.Relics, out _, out _));
            AssertAccepted(OfficialRunSave.Capture(run, OfficialRunSavePhase.ShopOpen), _official);

            var badFormat = OfficialRunSave.Capture(run, OfficialRunSavePhase.ShopOpen);
            badFormat.ShopSealUsedNodeId = "F9-N9";
            AssertRejected(badFormat, _official, "ShopSealUsedNodeId");

            var noVisit = OfficialRunSave.Capture(run, OfficialRunSavePhase.ShopOpen);
            noVisit.ShopSealUsedNodeId = "F3-N6";
            AssertRejected(noVisit, _official, "ShopSealUsedNodeId");

            var notShop = OfficialRunSave.Capture(run, OfficialRunSavePhase.ShopOpen);
            notShop.ShopSealUsedNodeId = "F2-N5";
            AssertRejected(notShop, _official, "ShopSealUsedNodeId");

            var noRelic = OfficialRunSave.Capture(run, OfficialRunSavePhase.ShopOpen);
            int idx = noRelic.Relics.IndexOf(RelicIds.NormalShopSeal);
            var sealRecord = noRelic.OwnedRelicRecords[idx];
            noRelic.Relics.RemoveAt(idx);
            noRelic.OwnedRelicRecords.RemoveAt(idx);
            noRelic.AppliedRelicGrantKeys.Remove(sealRecord.GrantKey);
            FindRecord(noRelic, RunInstanceKind.Relic, sealRecord.InstanceSequence).Retired = true;
            AssertRejected(noRelic, _official, "ShopSealUsedNodeId");
        }

        [Test]
        public void F04_MaxValueSequencesAndCounters_ReturnFalseWithoutThrowing_AndBoundaryValuesAreAccepted()
        {
            var existing = CreateRichOfficialRun();
            string before = OfficialRunSave.ToJson(OfficialRunSave.Capture(existing, OfficialRunSavePhase.ShopOpen));
            OfficialRunSaveDTO Fresh() => OfficialRunSave.Capture(existing, OfficialRunSavePhase.ShopOpen);

            var cases = new List<Action<OfficialRunSaveDTO>>
            {
                d => { d.IdRegistry.NextRelicSequence = int.MaxValue; },
                d => { d.IdRegistry.NextNodeBuffSequence = int.MaxValue; },
                d => { d.IdRegistry.NextBattleSessionSequence = int.MaxValue; },
                d => { d.IdRegistry.NextCardSequence = int.MaxValue; },
                d => { d.NextCardInstanceId = int.MaxValue; d.IdRegistry.NextCardSequence = int.MaxValue; },
                d =>
                {
                    var rec = FindRecord(d, RunInstanceKind.Relic, d.OwnedRelicRecords[0].InstanceSequence);
                    rec.Sequence = int.MaxValue;
                    d.OwnedRelicRecords[0].InstanceSequence = int.MaxValue;
                },
                d => { d.NextRunEffectEventSequence = int.MaxValue; },
                d => { d.NextFloorDebuffSequence = int.MaxValue; },
                d => { d.NextEventGeneration = int.MaxValue; },
            };
            foreach (var mutate in cases)
            {
                var dto = Fresh();
                mutate(dto);
                RunState restored = null;
                IReadOnlyList<string> errors = null;
                Assert.DoesNotThrow(() => OfficialRunSave.TryRestore(dto, _official, out restored, out errors));
                Assert.IsNull(restored);
                Assert.IsNotEmpty(errors);
                Assert.Throws<OfficialRunSaveFormatException>(() => OfficialRunSave.Restore(dto, _official));
            }
            Assert.AreEqual(before, OfficialRunSave.ToJson(OfficialRunSave.Capture(existing, OfficialRunSavePhase.ShopOpen)), "기존 런 무변경");

            // 경계값: 다음 발급 1회가 오버플로 없이 가능한 최대 카운터는 허용
            var boundary = Fresh();
            boundary.IdRegistry.NextMapNodeSequence = int.MaxValue - 1;
            boundary.IdRegistry.NextBattleSessionSequence = int.MaxValue - 1;
            boundary.NextRunEffectEventSequence = int.MaxValue - 1;
            AssertAccepted(boundary, _official);
            var r = OfficialRunSave.Restore(boundary, _official);
            Assert.AreEqual(int.MaxValue - 1, r.IdRegistry.BeginBattleSession().SessionId.SessionSequence);
        }

        /// <summary>CreateRichOfficialRun을 HP 0 패배로 끝내고 종료를 확정한 런 (`RD-13` S01, `RD-19` §7 ①).</summary>
        private RunState CreateEndedRichRun()
        {
            var run = CreateRichOfficialRun();
            run.CurrentHp = 0;
            run.Outcome = RunOutcome.Defeat;
            Assert.AreEqual(RunEndStatus.Confirmed, RunEndFlow.TryConfirmEnd(run, run.RunId, out _));
            return run;
        }

        [Test]
        public void A01_SettlementTarget_RoundTrips_WithoutRecalculation_AndWithoutProfileSettlement()
        {
            var run = CreateEndedRichRun();
            var end = run.EndConfirmation;
            var dto = OfficialRunSave.Capture(run, OfficialRunSavePhase.SettlementPending);
            Assert.IsNotNull(dto.Settlement);
            Assert.AreEqual(end.SettlementKey.EndNodeId, dto.Settlement.EndNodeId);

            string json = OfficialRunSave.ToJson(dto);
            var parsed = OfficialRunSave.FromJson(json);
            Assert.AreEqual(json, OfficialRunSave.ToJson(parsed), "JSON 왕복에서 확정값이 바뀌지 않는다");
            var restored = OfficialRunSave.Restore(parsed, _official);

            var rEnd = restored.EndConfirmation;
            Assert.IsNotNull(rEnd);
            Assert.AreEqual(end.SettlementKey, rEnd.SettlementKey);
            Assert.AreEqual(end.DefeatCause, rEnd.DefeatCause);
            var s0 = end.Snapshot;
            var s1 = rEnd.Snapshot;
            Assert.AreEqual(s0.RunId, s1.RunId);
            Assert.AreEqual(s0.ClassId, s1.ClassId);
            Assert.AreEqual(s0.DifficultyId, s1.DifficultyId);
            Assert.AreEqual(s0.Outcome, s1.Outcome);
            Assert.AreEqual(s0.ReachedFloor, s1.ReachedFloor);
            Assert.AreEqual(s0.ReachedNode, s1.ReachedNode);
            Assert.AreEqual(s0.ReachedNodeId, s1.ReachedNodeId);
            CollectionAssert.AreEqual(s0.CompletedNodeIds, s1.CompletedNodeIds);
            Assert.AreEqual(s0.ActivePlayMilliseconds, s1.ActivePlayMilliseconds);
            Assert.AreEqual(s0.EnemyKillCount, s1.EnemyKillCount);
            CollectionAssert.AreEqual(s0.BossKills.Select(b => b.BossDefinitionId + b.Floor + b.BattleExecutionId).ToList(),
                s1.BossKills.Select(b => b.BossDefinitionId + b.Floor + b.BattleExecutionId).ToList());
            CollectionAssert.AreEqual(s0.FinalDeck.Select(c => c.InstanceId + c.CardId).ToList(), s1.FinalDeck.Select(c => c.InstanceId + c.CardId).ToList());
            CollectionAssert.AreEqual(s0.FinalRelicIds, s1.FinalRelicIds);

            // 복원된 대상을 다시 계산하지 않는다: 통계는 같은 스냅숏으로 봉인되고, 결과 조회는 그 인스턴스를 돌려준다.
            Assert.IsTrue(restored.Statistics.IsSealed);
            Assert.IsFalse(restored.Statistics.IsActivePlayOpen);
            Assert.AreSame(s1, restored.ResultSnapshot);
            Assert.AreEqual(RunResultSnapshotStatus.AlreadyCaptured, RunStatisticsFlow.TryCaptureResult(restored, restored.RunId, out var again));
            Assert.AreSame(s1, again);
            Assert.AreEqual(RunEndStatus.AlreadyConfirmed, RunEndFlow.TryConfirmEnd(restored, restored.RunId, out var endAgain));
            Assert.AreSame(rEnd, endAgain);

            // Restore는 프로필 정산을 실행하지 않는다. 정산 대상은 IMP-048 경계(RunSettlementFlow)가 같은 키로 받는다.
            var ledger = new RunSettlementLedger();
            Assert.IsFalse(ledger.HasPendingSettlement);
            Assert.AreEqual(RunSettlementStatus.Pending, RunSettlementFlow.TryBegin(ledger, restored, restored.RunId, out var target));
            Assert.AreEqual(end.SettlementKey, target.Key);
        }

        [Test]
        public void A01_SettlementPending_MissingOrContradictoryTarget_IsRejected()
        {
            OfficialRunSaveDTO Fresh() => OfficialRunSave.Capture(CreateEndedRichRun(), OfficialRunSavePhase.SettlementPending);

            var missing = Fresh();
            missing.Settlement = null;
            AssertRejected(missing, _official, "Settlement");

            var runId = Fresh();
            runId.Settlement.RunId = "RUN-OTHER";
            AssertRejected(runId, _official, "Settlement.RunId");

            var outcome = Fresh();
            outcome.Settlement.Outcome = RunOutcome.Victory;
            AssertRejected(outcome, _official, "Settlement.Outcome");

            var endNode = Fresh();
            endNode.Settlement.EndNodeId = "F2-N5";
            AssertRejected(endNode, _official, "Settlement.EndNodeId");

            var cause = Fresh();
            cause.Settlement.DefeatCause = RunDefeatCause.None;
            AssertRejected(cause, _official, "Settlement.DefeatCause");

            var time = Fresh();
            time.Settlement.ActivePlayMilliseconds += 1;
            AssertRejected(time, _official, "Settlement.ActivePlayMilliseconds");

            var kills = Fresh();
            kills.Settlement.EnemyKillCount += 1;
            AssertRejected(kills, _official, "Settlement.EnemyKillCount");

            var deck = Fresh();
            deck.Settlement.FinalDeck.RemoveAt(0);
            AssertRejected(deck, _official, "Settlement.FinalDeck");

            var completed = Fresh();
            completed.Settlement.CompletedNodeIds.Add("F2-N1");
            AssertRejected(completed, _official, "Settlement.CompletedNodeIds");

            var inProgress = OfficialRunSave.Capture(CreateRichOfficialRun(), OfficialRunSavePhase.ShopOpen);
            inProgress.Settlement = Fresh().Settlement;
            AssertRejected(inProgress, _official, "Settlement");
        }

        [Test]
        public void A02_RunEffectEventSequence_ContinuesAfterRestore_WithoutReplayingEvents()
        {
            var run = CreateRunWithRetiredNodeBuff("RUN-IMP045A-A02", 4502L);
            int next = run.NextRunEffectEventSequence;
            Assert.Greater(next, 1, "획득·층 이동 사건이 발급되었다");
            var cid1Before = run.AppliedFloorDebuffSettlementKeys.OrderBy(k => k).ToList();

            var dto = OfficialRunSave.Capture(run, OfficialRunSavePhase.Map);
            Assert.AreEqual(next, dto.NextRunEffectEventSequence);
            string json = OfficialRunSave.ToJson(dto);
            Assert.That(json, Does.Contain("\"NextRunEffectEventSequence\":" + next));
            Assert.That(json, Does.Not.Contain("\"EffectEvents\""));
            var restored = OfficialRunSave.Restore(OfficialRunSave.FromJson(json), _official);

            Assert.AreEqual(next, restored.NextRunEffectEventSequence);
            Assert.AreEqual(0, restored.EffectEvents.Count, "사건 기록을 재생하지 않는다");
            Assert.AreEqual(0, restored.NodeBuffs.Count, "제거된 버프를 다시 적용하지 않는다");
            CollectionAssert.AreEqual(cid1Before, restored.AppliedFloorDebuffSettlementKeys.OrderBy(k => k).ToList());
            CollectionAssert.AreEquivalent(run.CompletedFloorTransitionKeys.ToList(), restored.CompletedFloorTransitionKeys.ToList());
            Assert.IsFalse(RunPersistentEffects.ProcessFloorTransition(restored, 1, 2), "같은 층 이동 키는 다시 처리하지 않는다");

            Assert.IsTrue(RunPersistentEffects.TryAcquireNodeBuff(
                restored, NodeBuffIds.AllyAtk, restored.EnsureRngStreams().Get(RngStreamKey.ForReward(2, 0)), out _, out _));
            Assert.AreEqual(next, restored.EffectEvents.Single().Sequence, "복원 뒤 새 사건은 이전 번호를 다시 쓰지 않는다");

            var zero = OfficialRunSave.Capture(run, OfficialRunSavePhase.Map);
            zero.NextRunEffectEventSequence = 0;
            AssertRejected(zero, _official, "NextRunEffectEventSequence");
            var max = OfficialRunSave.Capture(run, OfficialRunSavePhase.Map);
            max.NextRunEffectEventSequence = int.MaxValue;
            AssertRejected(max, _official, "NextRunEffectEventSequence");
        }

        [Test]
        public void REV01_BattleSessionCounter_Persists_AndRestoreDoesNotOpenSession()
        {
            var run = CreateRichOfficialRun();
            var first = run.IdRegistry.BeginBattleSession().SessionId;
            int counterAtSave = run.IdRegistry.NextBattleSessionSequence;

            string json = OfficialRunSave.ToJson(OfficialRunSave.Capture(run, OfficialRunSavePhase.ShopOpen));
            Assert.That(json, Does.Not.Contain("\"BattleSessionId\""));
            Assert.That(json, Does.Not.Contain("\"BattleEntities\""));
            var restored = OfficialRunSave.Restore(OfficialRunSave.FromJson(json), _official);
            Assert.AreEqual(counterAtSave, restored.IdRegistry.NextBattleSessionSequence, "Restore는 전투 세션을 만들지 않는다");

            var next = restored.IdRegistry.BeginBattleSession().SessionId;
            Assert.Greater(next.SessionSequence, first.SessionSequence);
            Assert.AreNotEqual(first, next);
            Assert.AreEqual(run.IdRegistry.BeginBattleSession().SessionId, next, "저장하지 않은 런과 같은 다음 세션 번호");
        }
    }
}
