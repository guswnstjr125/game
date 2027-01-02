using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DarkLegion.Core;
using DarkLegion.Sim;
using NUnit.Framework;

namespace DarkLegion.Core.Tests
{
    /// <summary>공식 60,000런을 묶음으로 나눠 재고, 멈춘 곳부터 이어 가고, 다시 읽어 표본 자격을 판정하는 도구 (IMP-064).</summary>
    [TestFixture]
    public sealed class Imp064BalanceMeasurementTests
    {
        private const string Commit = "d553dcb3ff5ad344b038091d6c3c6809a7a6edf0";
        private string _dir;

        [SetUp] public void SetUp() { _dir = Path.Combine(Path.GetTempPath(), "imp064-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(_dir); }
        [TearDown] public void TearDown() => Directory.Delete(_dir, true);

        private static BalanceShard Shard(long start = 1_000_001L, int count = 1, params string[] classes) =>
            new BalanceShard(BalanceArms.Official, start, count, classes.Length == 0 ? new[] { "NEC" } : classes, new[] { OfficialStrategyPolicyIds.Survive });

        private BalanceShardFile Measure(BalanceShard shard, string commit = Commit)
        {
            BalanceMeasurement.RunShard(shard, _dir, commit);
            return BalanceShardFile.Read(BalanceShardFile.PathOf(_dir, shard));
        }

        [Test]
        public void MeasuredRun_IsTheSameRunAsTheUnobservedOne()
        {
            var row = Measure(Shard()).Rows.Single();
            var plain = new OfficialCoreSimulator().Run(new OfficialSimRequest { ClassId = "NEC", Seed = 1_000_001L },
                OfficialStrategyPolicies.Create(OfficialStrategyPolicyIds.Survive, DesignDataFiles.LoadOfficial()));

            Assert.That(row.FinalStateHash, Is.EqualTo(plain.FinalStateHash));
            Assert.That(row.CommandTraceHash, Is.EqualTo(OfficialStateComparer.ComputeSha256(string.Join("\n", plain.CommandTrace))));
            Assert.That(row.Outcome, Is.EqualTo(plain.Outcome.ToString()));
            Assert.That(row.FinalGold, Is.EqualTo(plain.FinalGold));
            Assert.That(row.Battles.Count, Is.EqualTo(plain.Battles.Count));
        }

        [Test]
        public void GoldLedger_AddsUpToTheFinalGold()
        {
            var row = Measure(Shard()).Rows.Single();
            Assert.That(row.GoldMoves, Is.Not.Empty);
            Assert.That(row.StartGold + row.GoldMoves.Sum(m => m.Amount), Is.EqualTo(row.FinalGold));
        }

        [Test]
        public void StoredRows_GiveTheSameSampleFactsAsTheRunItself()
        {
            var file = Measure(Shard(1_000_001L, 2, "NEC", "HOL"));
            var facts = file.Rows.Select(r => r.ToSampleFact()).ToArray();

            Assert.That(facts.Select(f => f.ClassId + f.Seed), Is.EquivalentTo(new[] { "NEC1000001", "NEC1000002", "HOL1000001", "HOL1000002" }));
            Assert.That(facts.All(f => f.IsAcceptedFullRun && !f.IsTcr1Invalid && f.UsageLimitViolations.Count == 0), Is.True);
            Assert.That(facts.All(f => f.SeedSetKind == OfficialSeedSetKind.Holdout && f.SourceKind == OfficialRunSourceKind.NaturalBotSimulation), Is.True);
            Assert.That(facts.Select(f => f.SettingsKey).Distinct().Single(), Does.Contain("maxFloor=5"));
            Assert.That(facts.Select(f => f.ContentFingerprint).Distinct().Single(), Is.EqualTo(DesignDataFiles.LoadOfficial().ContentFingerprint));
        }

        [Test]
        public void FinishedShard_IsNotRunAgain_AndAnUnfinishedOneIs()
        {
            var shard = Shard();
            Assert.That(BalanceMeasurement.RunShard(shard, _dir, Commit), Is.EqualTo(BalanceShardStatus.Measured));
            Assert.That(BalanceMeasurement.RunShard(shard, _dir, Commit), Is.EqualTo(BalanceShardStatus.AlreadyComplete));

            string path = BalanceShardFile.PathOf(_dir, shard);
            File.Move(path, path + ".tmp"); // 쓰다가 멈춘 묶음은 임시 이름으로만 남는다.
            Assert.That(BalanceMeasurement.RunShard(shard, _dir, Commit), Is.EqualTo(BalanceShardStatus.Measured));
        }

        [Test]
        public void ShardFromAnotherBaseline_StopsInsteadOfMixing()
        {
            var shard = Shard();
            BalanceMeasurement.RunShard(shard, _dir, "another-commit");
            var ex = Assert.Throws<InvalidDataException>(() => BalanceMeasurement.RunShard(shard, _dir, Commit));
            Assert.That(ex.Message, Does.Contain("another-commit"));
        }

        [Test]
        public void DamagedShard_IsRejected()
        {
            var shard = Shard();
            BalanceMeasurement.RunShard(shard, _dir, Commit);
            string path = BalanceShardFile.PathOf(_dir, shard);
            var lines = BalanceShardFile.ReadLines(path).ToList();
            lines.RemoveAt(1);
            BalanceShardFile.WriteLines(path, lines);
            Assert.Throws<InvalidDataException>(() => BalanceShardFile.Read(path));
        }

        [Test]
        public void OfficialArm_RefusesSeedsOutsideTheHoldoutRange()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => BalanceMeasurement.RunShard(Shard(1L), _dir, Commit));
            Assert.Throws<ArgumentOutOfRangeException>(() => BalanceMeasurement.RunShard(Shard(1_005_000L, 2), _dir, Commit));
        }

        [Test]
        public void Check_ReportsEveryShortCell_AndNeverCallsAPartialSampleOfficial()
        {
            BalanceMeasurement.RunShard(Shard(), _dir, Commit);
            var check = BalanceMeasurement.Check(_dir, BalanceArms.Official);

            Assert.That(check.Rows, Is.EqualTo(1));
            Assert.That(check.Sample.IsSatisfied, Is.False);
            Assert.That(check.Sample.BlockingReasons.Count(r => r.StartsWith("CELL_SHORT:", StringComparison.Ordinal)), Is.EqualTo(12));
            Assert.That(check.Commits, Is.EqualTo(new[] { Commit }));
        }

        [Test]
        public void Check_ReportsTheSameRunMeasuredInTwoShards()
        {
            BalanceMeasurement.RunShard(Shard(), _dir, Commit);
            BalanceMeasurement.RunShard(Shard(1_000_001L, 1, "NEC", "HOL"), _dir, Commit);
            var check = BalanceMeasurement.Check(_dir, BalanceArms.Official);

            Assert.That(check.Rows, Is.EqualTo(3));
            Assert.That(check.DuplicateRunKeys, Is.EqualTo(new[] { OfficialCoreSimulator.FullRunId("NEC", 1_000_001L) + "/" + OfficialStrategyPolicyIds.Survive }));
        }

        /// <summary>RD-21 T21-06 (E3): 세 몬스터는 HP 6으로 나와 ATK 4 독이끼의 첫 공격을 HP 2로 버틴다.</summary>
        [TestCase("ELE", "RD15_C_ELE_NM02", 4)]
        [TestCase("BEA", "RD15_C_BEA_NM02", 4)]
        [TestCase("HOL", "RD15_C_HOL_NM01", 3)]
        public void T21_06_SixHpMonster_SurvivesTheFirstAtk4Hit(string cls, string card, int attack)
        {
            var simulator = new OfficialCoreSimulator();
            var adapter = simulator.OpenScenarioBattle(new OfficialBattleSimRequest { ClassId = cls, EncounterId = "ENC.F2.N1", RunSeed = 1, BattleSeed = 1 },
                run => { DlHbeEvaluator.ReplaceDeck(run, Enumerable.Repeat(card, 10).ToArray()); BalanceArms.ReplaceStartingRelics(run, null); }, null);
            var battle = adapter.Context;

            Assert.That(battle.PlayCard(battle.Player.Deck.Hand[0], null, SlotPosition.Front), Is.EqualTo(PlayResult.Ok));
            var ally = battle.Field.At(TeamType.Player, SlotPosition.Front);
            Assert.That((ally.MaxHP.FinalValue, ally.CurrentHP, ally.Attack.FinalValue, ally.Defense.FinalValue), Is.EqualTo((6, 6, attack, 0)));
            Assert.That(battle.Field.At(TeamType.Enemy, SlotPosition.Front).Attack.FinalValue, Is.EqualTo(4));

            // 1턴 의도는 소환 전에 정해져 플레이어를 때린다. 2턴 공격이 첫 피격이고, 독이끼의 독 1은 피격 뒤에 따로 깎인다.
            battle.EndPlayerTurn();
            Assert.That(ally.CurrentHP, Is.EqualTo(6));
            battle.StartPlayerTurn();
            battle.EndPlayerTurn();
            var hit = adapter.Events.SnapshotBatches().SelectMany(b => b.Events).First(e => e.Kind == BattleEventKind.DamageApplied && e.TargetEntityId.Equals(ally.EntityId));
            Assert.That((hit.DeltaValue, hit.AfterValue), Is.EqualTo((-4, 2)));
            Assert.That(ally.IsDead, Is.False);
            battle.StartPlayerTurn();
            battle.EndPlayerTurn();
            Assert.That(ally.IsDead, Is.True);
        }

        [Test]
        public void OfficialPlan_CoversEveryCellAndSeedExactlyOnce()
        {
            var seen = new HashSet<string>();
            foreach (var shard in BalanceMeasurement.PlanOfficial(7))
                foreach (string cls in shard.ClassIds)
                    foreach (string pol in shard.PolicyIds)
                        for (long s = shard.SeedStart; s < shard.SeedStart + shard.SeedCount; s++)
                            Assert.That(seen.Add(cls + pol + s), Is.True);
            Assert.That(seen.Count, Is.EqualTo(60_000));
        }

        [Test]
        public void StrategyDeck_PicksItsTargetCards_AndNeverAddsAMonsterWhenItIsAMagicDeck()
        {
            var arm = BalanceArms.Find("D-MAG-NEC");
            var row = Measure(new BalanceShard(arm, 1, 2, new[] { "NEC" }, new[] { OfficialStrategyPolicyIds.Survive })).Rows.First();
            var knowledge = OfficialPublicCatalogKnowledge.Default;
            var added = row.Acquired.Select(a => a.Split('|')[1]).ToArray();

            Assert.That(row.SeedSetKind, Is.EqualTo(nameof(OfficialSeedSetKind.Explore)));
            Assert.That(row.PolicyVersion, Does.EndWith("+D-MAG-NEC.r2"));
            Assert.That(row.Accepted, Is.True, string.Join(",", row.RejectionReasons));
            Assert.That(added, Has.Some.Matches<string>(c => BalanceArms.DeckCards("D-MAG-NEC").Contains(c)));
            Assert.That(added.Where(c => knowledge.GetCard(c).Type == CardType.Monster), Is.Empty);
        }

        [Test]
        public void EveryStrategyDeck_ListsOnlyOfficialCardsOfItsClass()
        {
            var knowledge = OfficialPublicCatalogKnowledge.Default;
            foreach (string deck in BalanceArms.DeckIds)
                foreach (string card in BalanceArms.DeckCards(deck))
                    Assert.That(knowledge.GetCard(card), Is.Not.Null, deck + " " + card);
            Assert.That(BalanceArms.DeckIds.Count, Is.EqualTo(15));
            Assert.That(BalanceArms.DeckCards("D-ELE-2").Count, Is.EqualTo(11));
            Assert.That(BalanceArms.DeckCards("D-PTR-BEA").Count, Is.EqualTo(14));
        }

        [TestCase("G0", 0)]
        [TestCase("G1", 1)]
        public void StartingRelicArm_ChangesOnlyTheStartingRelic(string id, int count)
        {
            var row = Measure(new BalanceShard(BalanceArms.Find(id), 1_000_001L, 1, new[] { "BEA" }, new[] { OfficialStrategyPolicyIds.Tempo })).Rows.Single();
            Assert.That(row.Accepted, Is.True, string.Join(",", row.RejectionReasons));
            Assert.That(row.Tcr1Invalid, Is.False);
            Assert.That(row.StartRelics.Length, Is.EqualTo(count));
            Assert.That(row.StartRelics, Has.None.EqualTo(RelicIds.StarterToken));
            Assert.That(row.FinalRelics, Has.None.EqualTo(RelicIds.StarterToken));
            Assert.That(row.PolicyVersion, Is.EqualTo("1.1"));
        }

        [Test]
        public void OnlyTheOfficialArm_IsAnOfficialSample() =>
            Assert.That(BalanceArms.All.Where(a => a.IsOfficialSample).Select(a => a.Id), Is.EqualTo(new[] { "official" }));

        [TestCase("D-MAG-HOL", "ENC.F1.B1")]
        [TestCase("D-PTR-BEA", "ENC.F1.N1")]
        public void SyntheticBattle_StartsPure_AndFieldsNoAlly(string deck, string encounter)
        {
            var rows = BalanceSyntheticBattles.Run(new OfficialCoreSimulator(), deck, encounter, OfficialStrategyPolicyIds.Survive, 3);
            Assert.That(rows.SelectMany(r => r.Errors), Is.Empty);
            Assert.That(rows.All(r => r.Damage.Sum() > 0), Is.True, "아무것도 하지 않은 전투는 측정이 아니다");
            Assert.That(rows.All(r => deck == "D-PTR-BEA" ? r.Damage[0] > 0 : r.Damage[1] == r.Damage.Sum()), Is.True);
        }

        [Test]
        public void SyntheticPlan_HasTwentyPureMagicCombinations() =>
            Assert.That(BalanceSyntheticBattles.Plan().Where(c => c.Deck != BalanceSyntheticBattles.PureTrapDeck).Select(c => c.Deck + c.Encounter).Distinct().Count(), Is.EqualTo(20));

        [Test]
        public void SyntheticBattle_CountsAnImpureDeckAsAnError()
        {
            var rows = BalanceSyntheticBattles.Run(new OfficialCoreSimulator(), "D-NEC-1", "ENC.F1.N1", OfficialStrategyPolicyIds.Tempo, 1);
            Assert.That(rows.Single().Errors, Does.Contain("ALLY_FIELDED").And.Contain("SUMMON_CONTRIBUTION"));
        }

        [Test]
        public void SyntheticFile_FromAnotherBaseline_IsRefused_NotSkipped()
        {
            string dir = Path.Combine(Path.GetTempPath(), "imp064-syn-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                var simulator = new OfficialCoreSimulator();
                var cell = ("D-MAG-HOL", "ENC.F1.B1", OfficialStrategyPolicyIds.Tempo);
                BalanceSyntheticBattles.RunAndStore(simulator, cell, 1, dir, "aaa");
                string file = Directory.GetFiles(dir).Single();
                byte[] before = File.ReadAllBytes(file);

                Assert.DoesNotThrow(() => BalanceSyntheticBattles.RunAndStore(simulator, cell, 1, dir, "aaa"));
                Assert.Throws<InvalidDataException>(() => BalanceSyntheticBattles.RunAndStore(simulator, cell, 1, dir, "bbb"));
                Assert.That(File.ReadAllBytes(file), Is.EqualTo(before));
            }
            finally { Directory.Delete(dir, true); }
        }

        [Test]
        public void CheckCli_DamagedShard_ReturnsTwo_AndKeepsTheFile()
        {
            var shard = Shard();
            BalanceMeasurement.RunShard(shard, _dir, Commit);
            string path = BalanceShardFile.PathOf(_dir, shard);
            var lines = BalanceShardFile.ReadLines(path).ToList();
            lines.RemoveAt(1);
            BalanceShardFile.WriteLines(path, lines);
            byte[] before = File.ReadAllBytes(path);
            var output = new StringWriter();
            var error = new StringWriter();

            int code = Imp064MeasureCli.Run(new[] { "--imp064-measure", "check", "--dir", _dir }, output, error);

            Assert.That(code, Is.EqualTo(2));
            Assert.That(error.ToString(), Does.Contain("묶음 내용이 머리말과 다르다"));
            Assert.That(File.ReadAllBytes(path), Is.EqualTo(before));
        }

        [Test]
        public void SyntheticCli_FromAnotherBaseline_ReturnsTwo_AndKeepsTheFile()
        {
            string dir = Path.Combine(Path.GetTempPath(), "imp064-syn-cli-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            var output = new StringWriter();
            var error = new StringWriter();
            try
            {
                var simulator = new OfficialCoreSimulator();
                var cell = BalanceSyntheticBattles.Plan().First();
                BalanceSyntheticBattles.RunAndStore(simulator, cell, 1, dir, "aaa");
                string file = Directory.GetFiles(dir).Single();
                byte[] before = File.ReadAllBytes(file);

                int code = Imp064MeasureCli.Run(new[] { "--imp064-measure", "synthetic", "--dir", dir, "--commit", "bbb", "--seeds", "1", "--workers", "1" }, output, error);

                Assert.That(code, Is.EqualTo(2));
                Assert.That(error.ToString(), Does.Contain("다른 기준으로 잰 합성 전투가 있다"));
                Assert.That(File.ReadAllBytes(file), Is.EqualTo(before));
            }
            finally { Directory.Delete(dir, true); }
        }

        [Test]
        public void MagicDeck_SpendsItsShopGoldOnRemovingMonstersFirst()
        {
            var rows = Measure(new BalanceShard(BalanceArms.Find("D-MAG-NEC"), 1, 4, new[] { "NEC" }, new[] { OfficialStrategyPolicyIds.Survive })).Rows;
            var knowledge = OfficialPublicCatalogKnowledge.Default;
            var firstPurchases = rows.SelectMany(r => r.GoldMoves.Where(m => m.NodeKind == "Shop").GroupBy(m => m.Floor).Select(g => g.First())).Where(m => m.Before >= 30).ToArray();

            Assert.That(firstPurchases.Length, Is.GreaterThan(0), "제거할 돈이 있던 상점이 없으면 시험이 아니다");
            Assert.That(firstPurchases.Select(m => m.Cause), Is.All.EqualTo(nameof(OfficialSimCommandKind.ShopRemoveCard)));
            Assert.That(rows.SelectMany(r => r.Removed).Where(x => x.StartsWith("Shop|")).Select(x => knowledge.GetCard(x.Split('|')[1]).Type), Is.All.EqualTo(CardType.Monster));
        }
    }
}
