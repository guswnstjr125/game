using System;
using System.Collections.Generic;
using System.Linq;
using DarkLegion.Core;
using DarkLegion.Sim;
using NUnit.Framework;
using Engine = DarkLegion.Sim.OfficialStatisticsEngine;

namespace DarkLegion.Core.Tests
{
    /// <summary>
    /// IMP-063 EXEC-03 PM-F02(집계)·F03·F04·F05. 표본은 손으로 만들고 기대값은 손으로 센다. 60,000건은 실행하지 않은 합성 사실이며 공식 측정 근거가 아니다.
    /// </summary>
    [TestFixture]
    [Category("IMP_063")]
    [Category("IMP_063_EXEC03")]
    public sealed class Imp063Exec03StatisticsTests
    {
        private const string Fp = "FP";
        private const string Bear = "RD15_C_BEA_TR01", Dart = "RD15_C_BEA_TR02";
        private static readonly string[] Classes = { "BEA", "ELE", "HOL", "NEC" };
        private static OfficialProductCatalog _catalog;

        [OneTimeSetUp]
        public void Load() => _catalog = DesignDataFiles.LoadOfficial();

        // ---------- F03: 12칸 각각의 5,000 대응 시드 ----------

        private static OfficialSampleFact Fact(string cls, string pol, long seed, OfficialSeedSetKind kind = OfficialSeedSetKind.Holdout,
            OfficialRunSourceKind source = OfficialRunSourceKind.NaturalBotSimulation, bool full = true, bool scoped = false, bool tcrInvalid = false,
            string settings = "S", string fp = Fp, string version = "1", string[] limits = null) =>
            new OfficialSampleFact("default", cls, pol, seed, kind, source, full, scoped, tcrInvalid, version, settings, fp, limits);

        private static List<OfficialSampleFact> Complete()
        {
            var list = new List<OfficialSampleFact>(60_000);
            foreach (string c in Classes)
                foreach (string p in OfficialStrategyPolicyIds.All)
                    for (long s = 1_000_001; s <= 1_005_000; s++) list.Add(Fact(c, p, s));
            return list;
        }

        [Test]
        public void Sample_IsSatisfied_OnlyWhenEveryCellHas5000PairedHoldoutSeeds()
        {
            var facts = Complete();
            var ok = OfficialSampleEligibility.Evaluate(facts, Fp);
            Assert.That(ok.IsSatisfied, Is.True, string.Join(";", ok.BlockingReasons));
            Assert.That(ok.Cells.Count, Is.EqualTo(12));
            Assert.That(ok.TotalPairedRuns, Is.EqualTo(60_000));

            // 한 칸이 1건 모자라고 다른 칸이 1건 많아 합계는 그대로 60,000이다.
            var moved = facts.Skip(1).Concat(new[] { Fact("NEC", OfficialStrategyPolicyIds.Tempo, 1_000_001) }).ToList();
            Assert.That(moved.Count, Is.EqualTo(60_000));
            var bad = OfficialSampleEligibility.Evaluate(moved, Fp);
            Assert.That(bad.IsSatisfied, Is.False);
            Assert.That(bad.Cells.Count(c => c.EligibleSeeds < 5_000), Is.GreaterThanOrEqualTo(1));
        }

        [Test]
        public void Sample_ExcessInOneCell_DoesNotFillAnother()
        {
            // 60,000건을 채웠지만 BEA|TEMPO에서 100건이 빠지고 그만큼 탐색·중복이 아닌 새 시드를 다른 칸에 더했다.
            var facts = Complete();
            facts.RemoveAll(f => f.ClassId == "BEA" && f.PolicyId == OfficialStrategyPolicyIds.Tempo && f.Seed <= 1_000_100);
            for (int i = 1; i <= 100; i++) facts.Add(Fact("ELE", OfficialStrategyPolicyIds.Tempo, 1_005_000 + i));
            Assert.That(facts.Count, Is.EqualTo(60_000));
            var r = OfficialSampleEligibility.Evaluate(facts, Fp);
            Assert.That(r.IsSatisfied, Is.False);
            Assert.That(r.Cells.Single(c => c.ClassId == "BEA" && c.PolicyId == OfficialStrategyPolicyIds.Tempo).EligibleSeeds, Is.EqualTo(4_900));
            Assert.That(r.BlockingReasons, Has.Some.Contains("CELL_SHORT:default|BEA|" + OfficialStrategyPolicyIds.Tempo + ":4900/5000"));
            Assert.That(r.BlockingReasons, Does.Contain("HOLDOUT_SEED_OUT_OF_RANGE"));
            // 다른 칸은 시드가 5,000개여도 짝이 4,900개뿐이다.
            Assert.That(r.Cells.All(c => c.PairedSeeds == 4_900), Is.True);
        }

        [TestCase("explore", "EXPLORE_AND_HOLDOUT_MIXED")]
        [TestCase("duplicate", "DUPLICATE_SEEDS")]
        [TestCase("settings", "RUN_SETTINGS_MISMATCH")]
        [TestCase("version", "POLICY_VERSION_MISMATCH")]
        [TestCase("fixture", "NON_NATURAL_BOT_SOURCE")]
        [TestCase("human", "NON_NATURAL_BOT_SOURCE")]
        [TestCase("scoped", "CELL_SHORT")]
        [TestCase("notfull", "CELL_SHORT")]
        [TestCase("tcr", "TCR1_INVALID_RUN_PRESENT")]
        [TestCase("fingerprint", "CONTENT_FINGERPRINT_MISMATCH")]
        [TestCase("L01", "USAGE_LIMIT:L01_ORIGINAL_REQUEST_MISSING")]
        [TestCase("L02", "USAGE_LIMIT:L02_BATTLE_EVENT_LEDGER_MISSING")]
        [TestCase("L03", "USAGE_LIMIT:L03_CONTENT_HASH_IS_NOT_PROVENANCE")]
        public void Sample_OneBadRunAmong60000_IsRefused(string defect, string reason)
        {
            var facts = Complete();
            const string pol = OfficialStrategyPolicyIds.Tempo;
            if (defect == "explore") facts.Add(Fact("BEA", pol, 17, OfficialSeedSetKind.Explore));
            else if (defect == "duplicate") facts.Add(Fact("BEA", pol, 1_000_001));
            else
                facts[0] = defect switch
                {
                    "settings" => Fact("BEA", pol, 1_000_001, settings: "T"),
                    "version" => Fact("BEA", pol, 1_000_001, version: "2"),
                    "fixture" => Fact("BEA", pol, 1_000_001, source: OfficialRunSourceKind.PreparedTestFixture),
                    "human" => Fact("BEA", pol, 1_000_001, source: OfficialRunSourceKind.HumanPlay),
                    "scoped" => Fact("BEA", pol, 1_000_001, full: false, scoped: true),
                    "notfull" => Fact("BEA", pol, 1_000_001, full: false),
                    "tcr" => Fact("BEA", pol, 1_000_001, tcrInvalid: true),
                    "fingerprint" => Fact("BEA", pol, 1_000_001, fp: "OTHER"),
                    _ => Fact("BEA", pol, 1_000_001, limits: new[] { reason.Substring("USAGE_LIMIT:".Length) })
                };
            var r = OfficialSampleEligibility.Evaluate(facts, Fp);
            Assert.That(r.IsSatisfied, Is.False);
            Assert.That(r.BlockingReasons, Has.Some.StartsWith(reason));
        }

        [Test]
        public void Sample_FactsComeFromTheRunItself_AndScopedRunsNeverCount()
        {
            var sim = new OfficialCoreSimulator(_catalog);
            var plan = OfficialSeedPlan.CreateGrid("f03", new[] { "NEC" }, new[] { OfficialStrategyPolicyIds.Tempo }, new[] { 1_000_001L },
                OfficialSimScope.UpToFloor, 1, OfficialSeedSetKind.Holdout);
            var run = OfficialStatisticsRunner.ExecuteSeedPlan(plan, sim).Single();
            var f = OfficialSampleFact.From(run, Engine.ValidateInput(run), false);
            Assert.That((f.ClassId, f.PolicyId, f.Seed, f.ContentFingerprint), Is.EqualTo(("NEC", OfficialStrategyPolicyIds.Tempo, 1_000_001L, _catalog.ContentFingerprint)));
            Assert.That(f.IsScopedRun, Is.True);
            Assert.That(f.UsageLimitViolations, Is.Empty);
            Assert.That(OfficialSampleEligibility.Evaluate(new[] { f }, _catalog.ContentFingerprint).TotalEligibleRuns, Is.Zero);

            // L01: 원본 요청 없이 결과만 넘기면 위반이다.
            var bare = new OfficialValidatedRunInput(run.Result, (OfficialSimRequest)null, run.Policy, _catalog, telemetry: run.Telemetry);
            Assert.That(OfficialSampleFact.From(bare, Engine.ValidateInput(bare), false).UsageLimitViolations, Does.Contain("L01_ORIGINAL_REQUEST_MISSING"));
        }

        // ---------- F04: 손으로 만든 런 ----------

        private static OfficialBattleTelemetry Battle(string[] relics = null, string[] opportunities = null, (string id, int n)[] triggers = null, int rounds = 5,
            OfficialTrapObservation[] traps = null, int floor = 1, bool boss = false, bool? won = true, int trapDamage = 0) => new OfficialBattleTelemetry
        {
            Floor = floor, Rounds = rounds, RelicIdsAtStart = relics ?? new string[0], RelicOpportunityIds = opportunities ?? new string[0],
            RelicTriggerCounts = (triggers ?? new (string, int)[0]).ToDictionary(t => t.id, t => t.n),
            Traps = traps ?? new OfficialTrapObservation[0], EncounterId = "E",
            Tcr1Input = new Tcr1BattleInput(0, "E", trapDamage, 0, new[] { new Tcr1DamageRecord(Tcr1Category.Trap, trapDamage, 0, Bear) },
                new Tcr1EnemyAttackRecord[0], isBossBattle: boss, battleWon: won)
        };

        private static Engine.ProcessedRunRecord Run(OfficialBattleTelemetry[] battles, string[] finalRelics = null, string cls = "BEA", bool won = false,
            OfficialEventObservation[] events = null, OfficialNodeBuffObservation[] buffs = null, int sealOpportunities = 0, int sealTriggers = 0,
            OfficialSimOutcome outcome = OfficialSimOutcome.Defeat, bool scoped = false, Tcr1RunEvaluation tcr = null, IEnumerable<OfficialSimBattleRecord> records = null)
        {
            var result = new OfficialSimResult { ClassId = cls, Outcome = outcome };
            result.FinalRelicIds.AddRange(finalRelics ?? new string[0]);
            result.Battles.AddRange(records ?? new OfficialSimBattleRecord[0]);
            var t = new OfficialRunTelemetry(battles, null, null, null, events, buffs, sealOpportunities, sealTriggers);
            return new Engine.ProcessedRunRecord
            {
                Input = new OfficialValidatedRunInput(result, (OfficialSimRequest)null, null, _catalog, telemetry: t),
                Validation = new OfficialConsumerValidationReport(true, null, null, scoped ? OfficialSimUsageKind.ScopedRun : OfficialSimUsageKind.FullRun, true, !scoped, won, false, null),
                Tcr1 = tcr
            };
        }

        [Test]
        public void RelicRate_CountsOnlyBattlesAfterAcquisitionThatCouldTrigger()
        {
            const string n04 = "RD17-N04";
            // 런 1: 전투 5번 중 3번째부터 보유. 보유 3전 = 발동 1(2회), 기회만 1, 기회 없음 1. 런 2: 끝까지 얻지 못함 → 어느 분모에도 없다.
            var runs = new[]
            {
                Run(new[]
                {
                    Battle(), Battle(),
                    Battle(new[] { n04 }, new[] { n04 }, new[] { (n04, 2) }),
                    Battle(new[] { n04 }, new[] { n04 }),
                    Battle(new[] { n04 })
                }, new[] { n04 }),
                Run(new[] { Battle(), Battle() })
            };
            var r = Engine.BuildRelicStats(runs, runs, _catalog).Single(x => x.RelicId == n04);
            Assert.That((r.PreAcquisitionBattles, r.BattlesWithOwnership, r.UntriggerableBattles), Is.EqualTo((2, 3, 1)));
            Assert.That((r.TriggeredBattles, r.OpportunityBattles, r.ActualTriggerCount), Is.EqualTo((1, 2, 2)));
            Assert.That(r.TriggerRate, Is.EqualTo(0.5));
        }

        [Test]
        public void ShopSeal_IsMeasuredPerShopRefresh_AndUnownedRelicHasNoRate()
        {
            const string seal = "RD17-N08";
            var runs = new[] { Run(new[] { Battle(new[] { seal }), Battle(new[] { seal }) }, new[] { seal }, sealOpportunities: 4, sealTriggers: 3) };
            var stats = Engine.BuildRelicStats(runs, runs, _catalog);
            var r = stats.Single(x => x.RelicId == seal);
            Assert.That((r.OpportunityUnit, r.TriggeredBattles, r.OpportunityBattles, r.TriggerRate), Is.EqualTo(("ShopRefresh", 3, 4, (double?)0.75)));
            Assert.That(stats.Single(x => x.RelicId == "RD17-N01").TriggerRate, Is.Null);
        }

        private static OfficialTrapObservation Trap(string id, int seq, int installed, int? fired, int cap = 0, string removal = "") =>
            new OfficialTrapObservation(id, seq, installed) { FiredRound = fired, RemovedRound = fired, RemovalReason = removal, CapReachedRounds = cap };

        [Test]
        public void TrapStats_KeepEachTrapsOwnFireRounds_AndSeparateTheFieldCap()
        {
            var runs = new[]
            {
                Run(new[]
                {
                    Battle(rounds: 6, trapDamage: 9, traps: new[] { Trap(Bear, 1, 1, 1, cap: 2), Trap(Bear, 2, 2, 4), Trap(Dart, 3, 1, 5, cap: 2), Trap(Dart, 4, 1, null, cap: 1, removal: "Expired") }),
                    Battle(rounds: 4)
                })
            };
            runs[0].Input.Telemetry.Battles[0].TrapCapReachedRounds = 2;
            var traps = _catalog.OfficialCardIds.Select(id => _catalog.Cards.Get(id)).Where(c => c.Trap != null).ToArray();
            var stats = Engine.BuildTrapStats(runs, runs, traps);
            var bear = stats.Single(t => t.CardId == Bear);
            var dart = stats.Single(t => t.CardId == Dart);
            Assert.That((bear.InstalledCount, bear.FiredCount, bear.UnfiredCount, bear.ExpiredCount), Is.EqualTo((2, 2, 0, 0)));
            Assert.That(bear.MeanRoundsToFire, Is.EqualTo(1.0), "(0 + 2) / 2");
            Assert.That((dart.InstalledCount, dart.FiredCount, dart.UnfiredCount, dart.ExpiredCount), Is.EqualTo((2, 1, 1, 1)));
            Assert.That(dart.MeanRoundsToFire, Is.EqualTo(4.0), "다른 함정의 라운드가 섞이지 않는다");
            Assert.That((bear.CapReachedRounds, dart.CapReachedRounds), Is.EqualTo((2, 3)));
            Assert.That((bear.StrategyContributionHpUnits, dart.StrategyContributionHpUnits), Is.EqualTo((9L, 0L)));
            var field = Engine.BuildTrapFieldSummary(runs);
            Assert.That((field.BattlesObserved, field.BattlesWithTraps, field.RoundsObserved, field.CapReachedRounds), Is.EqualTo((2, 1, 10, 2)));
            Assert.That(field.CapReachedRoundRate, Is.EqualTo(0.2));
        }

        private static IReadOnlyList<Rd21MeasurementItemStatus> Items(Engine.ProcessedRunRecord[] runs, OfficialHumanPlayObservation[] human = null,
            IReadOnlyList<CrnComparisonReport> crn = null, bool valid = true)
        {
            int full = runs.Count(r => r.Validation.IsFullRunEligible), wins = runs.Count(r => r.Validation.IsFullRunVictory);
            var pop = new OfficialPopulationSummary(runs.Length, runs.Length, runs.Length, full, wins, wins, full - wins, 0, runs.Length - full, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0,
                new Dictionary<string, int>(), valid, null);
            return Engine.BuildRd21Items16(new Engine.Rd21Inputs
            {
                Population = pop, Accepted = runs, ByClass = new MultiDimensionalStatSlice[0], ByFloor = new[] { new FloorStatSlice(1, 0, 0, 0, 0, 0, null, null) },
                ByBoss = new BossStatSlice[0], ByCard = new CardContributionStat[0],
                ByRelic = Engine.BuildRelicStats(runs, runs, _catalog), StrategyDiversity = Engine.ComputeDiversity(new Dictionary<string, int>()),
                Tcr1 = Engine.BuildTcr1Summary(runs.ToList()), StartingRelic = Engine.EvaluateStartingRelicPaired(null),
                Crn = crn ?? new CrnComparisonReport[0], Human = human ?? new OfficialHumanPlayObservation[0],
                Sample = OfficialSampleEligibility.Evaluate(null, Fp), Catalog = _catalog
            });
        }

        private static Rd21Measurement M(IReadOnlyList<Rd21MeasurementItemStatus> items, string id) => items.SelectMany(i => i.Measurements).Single(m => m.Id == id);

        [Test]
        public void Items16_UnrunMeasurementsAreUnmeasured_NeverZeroOrPass()
        {
            var items = Items(new Engine.ProcessedRunRecord[0]);
            Assert.That(items.Select(i => i.Number), Is.EqualTo(Enumerable.Range(1, 16)));
            foreach (var i in items)
            {
                Assert.That(i.Status, Is.Not.EqualTo(OfficialMetricStatus.Computed), i.Code + ": 표본이 없다");
                Assert.That(i.IsJudgeable, Is.False, i.Code);
                foreach (var m in i.Measurements)
                {
                    Assert.That(m.Value, Is.Null, m.Id);
                    Assert.That(m.UnmeasuredReason, Is.Not.Empty, m.Id);
                }
            }
            Assert.That(items.SelectMany(i => i.Measurements).Select(m => m.Id), Is.Unique);
        }

        [Test]
        public void Item9_YoungWolfSplit_UsesEvolvedWolvesAsDenominator()
        {
            var a = Battle(); a.YoungWolfFieldedCount = 12; a.YoungWolfForestCount = 7; a.YoungWolfRedCount = 1;
            var b = Battle(); b.YoungWolfFieldedCount = 3; b.YoungWolfForestCount = 2;
            var items = Items(new[] { Run(new[] { a, b }) });
            Assert.That((M(items, "M09.RED").Numerator, M(items, "M09.RED").Denominator), Is.EqualTo((1L, 10L)));
            Assert.That(M(items, "M09.FOREST").Value, Is.EqualTo(0.9));
            Assert.That((M(items, "M09.EVOLVED").Numerator, M(items, "M09.EVOLVED").Denominator), Is.EqualTo((10L, 15L)));
        }

        [Test]
        public void Item10_FusionMaterialSurvival_ExcludesBattlesThatNeverReachedRound2()
        {
            var a = Battle(); a.EleFusionMaterialObservedCount = 4; a.EleFusionMaterialR2SurvivedCount = 3; a.EleFusionMaterialIneligibleCount = 2;
            var m = M(Items(new[] { Run(new[] { a }, cls: "ELE") }), "M10.R2_SURVIVAL");
            Assert.That((m.Numerator, m.Denominator, m.Excluded, m.Value), Is.EqualTo((3L, 4L, 2L, (double?)0.75)));
        }

        [Test]
        public void Items11And15_StayUnmeasured_UntilARealComparisonExists()
        {
            var runs = new[] { Run(new[] { Battle() }) };
            var items = Items(runs);
            Assert.That(items[10].Status, Is.EqualTo(OfficialMetricStatus.Unmeasured));
            Assert.That(items[14].Status, Is.EqualTo(OfficialMetricStatus.Unmeasured));
            Assert.That(items[14].EligibleDenominator, Is.Zero, "정해 둔 2,500을 표본 수로 적지 않는다");

            var crn = Engine.ComputeCrnFromPairs("ENEMY_ATK_SENSITIVITY.RD16-N51", "run", "BASE", "ATK+1", "atk",
                new[] { new CrnPairObservation(1, "BEA", "P", 0.0, 1.0), new CrnPairObservation(2, "BEA", "P", 1.0, 1.0), new CrnPairObservation(3, "BEA", "P", 1.0, 1.0), new CrnPairObservation(4, "BEA", "P", 0.0, 1.0) });
            var measured = Items(runs, crn: new[] { crn })[14];
            Assert.That(measured.Status, Is.EqualTo(OfficialMetricStatus.Computed));
            Assert.That(Math.Abs(measured.PrimaryNumericValue.Value), Is.EqualTo(0.5));
            Assert.That(measured.EligibleDenominator, Is.EqualTo(4));
        }

        [Test]
        public void Item12_LongFinishedBattlesAreNotTheUnfinishedAlert()
        {
            var records = Enumerable.Range(0, 10).Select(i => new OfficialSimBattleRecord
            {
                EncounterId = "E", Turns = i < 3 ? 25 : 4, SimOutcome = i == 0 ? OfficialSimOutcome.Unfinished : OfficialSimOutcome.Victory
            }).ToArray();
            var items = Items(new[] { Run(new[] { Battle() }, records: records) });
            Assert.That((M(items, "M12.R20_PLUS").Numerator, M(items, "M12.R20_PLUS").Denominator), Is.EqualTo((3L, 10L)));
            Assert.That((M(items, "M12.R20_UNFINISHED").Numerator, M(items, "M12.R20_UNFINISHED").Denominator), Is.EqualTo((1L, 10L)));
        }

        [Test]
        public void Item13_EventsAndP3_KeepTheirOwnDenominators()
        {
            const string altar = "EVT_BLOOD_ALTAR", chest = "EVT_CURSED_CHEST";
            OfficialEventObservation Ev(string id, int? option, bool death = false) => new OfficialEventObservation(id, "n") { SelectedOption = option, CausedDeath = death };
            OfficialNodeBuffObservation Buff(int order, int node, int battles, bool resolved) =>
                new OfficialNodeBuffObservation("B", order, 1, node, 1) { BattlesApplied = battles, Resolved = resolved };
            var items = Items(new[]
            {
                Run(new[] { Battle() }, events: new[] { Ev(altar, 1), Ev(altar, 2, true), Ev(altar, null), Ev(chest, 1) },
                    buffs: new[] { Buff(1, 3, 0, true), Buff(2, 3, 2, true), Buff(3, 3, 0, false), Buff(4, 5, 0, true) })
            });
            Assert.That((M(items, "M13." + altar + ".SELECT").Numerator, M(items, "M13." + altar + ".SELECT").Denominator), Is.EqualTo((2L, 3L)));
            Assert.That((M(items, "M13." + altar + ".DEATH").Numerator, M(items, "M13." + altar + ".DEATH").Denominator), Is.EqualTo((1L, 2L)));
            Assert.That((M(items, "M13." + chest + ".SELECT").Numerator, M(items, "M13." + chest + ".SELECT").Denominator), Is.EqualTo((1L, 1L)));
            Assert.That(M(items, "M13.EVT_DARK_WAGER.SELECT").Status, Is.EqualTo(OfficialMetricStatus.Unmeasured), "조우하지 않은 이벤트는 0%가 아니다");
            var p3 = M(items, "M13.P3_ZERO_COMBAT");
            Assert.That((p3.Numerator, p3.Denominator, p3.Excluded), Is.EqualTo((1L, 2L, 1L)), "3번 노드 버프만, 끝나지 않은 버프는 분모에서 뺀다");
            Assert.That(items[12].Measurements.Count, Is.EqualTo(17), "이벤트 8종 × 2 + P3");
        }

        [Test]
        public void Item16_KeepsSkillTiersApart()
        {
            var items = Items(new Engine.ProcessedRunRecord[0], new[]
            {
                new OfficialHumanPlayObservation("a", "NEC", OfficialHumanSkillTier.NoviceUnder3Runs, 100, 10, false, true),
                new OfficialHumanPlayObservation("b", "NEC", OfficialHumanSkillTier.NoviceUnder3Runs, 300, 30, false, false)
            });
            Assert.That(M(items, "M16.NOVICE.BATTLE_MS").Value, Is.EqualTo(200));
            Assert.That(M(items, "M16.NOVICE.NON_BATTLE_MS").Value, Is.EqualTo(20));
            Assert.That((M(items, "M16.NOVICE.F1_BOSS").Numerator, M(items, "M16.NOVICE.F1_BOSS").Denominator), Is.EqualTo((1L, 2L)));
            Assert.That(M(items, "M16.EXPERIENCED.BATTLE_MS").Value, Is.Null, "숙련 표본이 없으면 신규 값으로 메우지 않는다");
            Assert.That(items[15].IsJudgeable, Is.False);
        }

        [Test]
        public void Items_AreInvalid_WhenTheMeasurementIsInvalid()
        {
            var b = Battle(); b.YoungWolfFieldedCount = 1; b.YoungWolfForestCount = 1;
            Assert.That(Items(new[] { Run(new[] { b }) }, valid: false)[8].Status, Is.EqualTo(OfficialMetricStatus.InvalidMeasurement));
        }

        // ---------- F02: 전략별 집계 ----------

        [Test]
        public void StrategyReport_KeepsForfeitsAndScopedRunsOutOfTheWinRate()
        {
            Tcr1BattleInput B(int i, int monsters, bool boss, int amount) => new Tcr1BattleInput(i, "E" + i, amount, 0,
                new[] { new Tcr1DamageRecord(Tcr1Category.Trap, amount, 0, Bear) }, new Tcr1EnemyAttackRecord[0],
                strategyContext: new Tcr1BattleStrategyContext(i, i + 1, monsters, 3, 0, 0, true, false), isBossBattle: boss, battleWon: true);
            Tcr1RunEvaluation Pure(int formedAt) => OfficialTcr1Engine.EvaluateRun(
                Enumerable.Range(0, 4).Select(i => B(i, i < formedAt ? 2 : 0, i == 3, 10 + i)).ToArray(), new Tcr1RunStrategyContext(0, 0, false, 0, 10, null));
            var none = new OfficialBattleTelemetry[0];
            var s = Engine.BuildTcr1Summary(new List<Engine.ProcessedRunRecord>
            {
                Run(none, won: true, tcr: Pure(1), outcome: OfficialSimOutcome.Victory),
                Run(none, tcr: Pure(3)),
                Run(none, tcr: Pure(0), outcome: OfficialSimOutcome.Forfeited),
                Run(none, tcr: Pure(0), scoped: true)
            });
            var pure = s.Strategies.Single(x => x.Strategy == Tcr1StrategyClass.PureTrap);
            Assert.That((pure.TotalRuns, pure.EligibleFullRuns, pure.Wins, pure.Forfeits, pure.ScopedOrStandaloneRuns), Is.EqualTo((4, 2, 1, 1, 1)));
            Assert.That((pure.FormedRuns, pure.UnformedRuns), Is.EqualTo((2, 0)));
            Assert.That(pure.MeanFormationBattle, Is.EqualTo(3.0), "(2번째 + 4번째 전투) / 2");
            Assert.That(pure.EarliestFormationFloor, Is.EqualTo(2));
            var segment = pure.Segments.Single(g => g.Kind == Tcr1BattleSegmentKind.PureTrap);
            Assert.That((segment.BattleCount, segment.BossBattleCount), Is.EqualTo((4, 2)), "3전 + 1전, 이행 구간은 따로");
            Assert.That(pure.Segments.Sum(g => g.BattleCount), Is.EqualTo(8));
            Assert.That(pure.BossContributionByCategory[Tcr1Category.Trap], Is.EqualTo(26), "13 + 13");
            Assert.That(pure.ContributionByCategory[Tcr1Category.Trap], Is.EqualTo(92), "(10+11+12+13) × 2");
            Assert.That(s.Strategies.Sum(x => x.TotalRuns), Is.EqualTo(4), "한 런은 한 전략에만");
            Assert.That(s.StrategyCounts[Tcr1StrategyClass.PureTrap], Is.EqualTo(2));
        }

        // ---------- F05: 시작 유물 최종 판정 ----------

        private static StartingRelicArmEvidence Arm(string cls, string pol, long seed, bool won, string[] relics, OfficialSeedSetKind kind,
            string settings = "S", OfficialRunSourceKind source = OfficialRunSourceKind.NaturalBotSimulation) =>
            new StartingRelicArmEvidence(cls, pol, "1", seed, seed, settings, Fp, source, kind, true, won, relics);

        private static string Starter(string cls) => cls == "NEC" ? "RD17-S01" : cls == "ELE" ? "RD17-S02" : cls == "BEA" ? "RD17-S03" : "RD17-S04";

        /// <summary>정책마다 n쌍. G0 40%, G1 45%, G2 50% → ΔW 10%p.</summary>
        private static List<StartingRelicPairedSeedObservation> Pairs(int perPolicy, long firstSeed, OfficialSeedSetKind kind, bool evidence = true)
        {
            var list = new List<StartingRelicPairedSeedObservation>();
            foreach (string c in Classes)
                foreach (string p in OfficialStrategyPolicyIds.All)
                    for (int i = 0; i < perPolicy; i++)
                    {
                        long s = firstSeed + i;
                        bool g0 = i * 10 < perPolicy * 4, g1 = i * 20 < perPolicy * 9, g2 = i * 10 < perPolicy * 5;
                        list.Add(new StartingRelicPairedSeedObservation(s, c, p, Fp, g0, g1, g2, null, null,
                            evidence ? Arm(c, p, s, g0, new string[0], kind) : null,
                            evidence ? Arm(c, p, s, g1, new[] { "RD17-N01" }, kind) : null,
                            evidence ? Arm(c, p, s, g2, new[] { Starter(c) }, kind) : null));
                    }
            return list;
        }

        [Test]
        public void EightPairs_NeverSatisfyTheOfficialVerdict()
        {
            // 지시서의 반례: 4클래스 × 2쌍, G0 패·G1 패·G2 승. 점추정은 완벽하고 SE는 0이다.
            var rows = Classes.SelectMany(c => new[] { 1L, 2L }.Select(s =>
                new StartingRelicPairedSeedObservation(s, c, OfficialStrategyPolicyIds.Tempo, Fp, false, false, true))).ToArray();
            var r = Engine.EvaluateStartingRelicPaired(rows);
            Assert.That(r.MeanDeltaW, Is.EqualTo(1.0));
            Assert.That(r.RatioMaxOverMin, Is.EqualTo(1.0));
            Assert.That(r.Classes.All(c => c.RelativePercent == 100.0 && c.DeltaWG2MinusG0Se == 0.0), Is.True, "전제: 반례의 수치");
            Assert.That(r.MeetsBothPointEstimateCriteria, Is.True);
            Assert.That(r.IsOfficialConfidenceIntervalVerdictSatisfied, Is.False);
            Assert.That(r.IsProvisionalCiSatisfied, Is.False, "분산 0은 확실하다는 뜻이 아니다");
            Assert.That(r.Status, Is.EqualTo("POINT_ESTIMATE_MET_CI_NOT_YET_SATISFIED"));
            Assert.That(r.FinalVerdictBlockers, Does.Contain("STAGE1_OFFICIAL_MEASUREMENT_MISSING"));
            Assert.That(r.FinalVerdictBlockers, Does.Contain("STAGE2_SAMPLE_SIZE_NOT_DETERMINED_MS08"));
            Assert.That(r.FinalVerdictBlockers, Does.Contain("STAGE2:G0_RUN_EVIDENCE_MISSING:8"));
        }

        [Test]
        public void FinalVerdict_NeedsBothStages_AndEachMissingPieceBlocksIt()
        {
            var stage1 = Pairs(5_000, 1, OfficialSeedSetKind.Explore);
            var stage2 = Pairs(2_000, 1_000_001, OfficialSeedSetKind.Holdout);
            var plan = new StartingRelicStage2Plan(6_000, "TEST-ONLY");
            var ok = Engine.EvaluateStartingRelicPaired(stage2, plan, stage1);
            Assert.That(ok.FinalVerdictBlockers, Is.Empty);
            Assert.That(ok.IsOfficialConfidenceIntervalVerdictSatisfied, Is.True, ok.Status);

            void Blocked(string reason, IEnumerable<StartingRelicPairedSeedObservation> s2, StartingRelicStage2Plan p, IEnumerable<StartingRelicPairedSeedObservation> s1)
            {
                var r = Engine.EvaluateStartingRelicPaired(s2, p, s1);
                Assert.That(r.FinalVerdictBlockers, Has.Some.StartsWith(reason));
                Assert.That(r.IsOfficialConfidenceIntervalVerdictSatisfied, Is.False, reason);
                Assert.That(r.IsProvisionalCiSatisfied, Is.True, "잠정 구간과 최종 판정은 다른 값이다: " + reason);
                Assert.That(r.Status, Is.EqualTo("PROVISIONAL_CI_MET_FINAL_VERDICT_NOT_ALLOWED"));
            }
            Blocked("STAGE2_SAMPLE_SIZE_NOT_DETERMINED_MS08", stage2, null, stage1);
            Blocked("STAGE2_SHORT:BEA:6000/6001", stage2, new StartingRelicStage2Plan(6_001, "TEST-ONLY"), stage1);
            Blocked("STAGE1_OFFICIAL_MEASUREMENT_MISSING", stage2, plan, null);
            Blocked("STAGE1_SHORT:BEA|", stage2, plan, stage1.Skip(1));
            Blocked("STAGE2_REUSES_STAGE1_SEEDS", Pairs(2_000, 1, OfficialSeedSetKind.Holdout), plan, stage1);
            Blocked("STAGE2:NOT_CONFIRMATION_SEEDS", Pairs(2_000, 1_000_001, OfficialSeedSetKind.Explore), plan, stage1);
            Blocked("STAGE2:G0_RUN_EVIDENCE_MISSING:24000", Pairs(2_000, 1_000_001, OfficialSeedSetKind.Holdout, evidence: false), plan, stage1);
        }

        [Test]
        public void Evidence_MustBeThreeRealRunsOfTheSamePair()
        {
            const string pol = OfficialStrategyPolicyIds.Tempo;
            const OfficialSeedSetKind k = OfficialSeedSetKind.Holdout;
            StartingRelicPairedSeedObservation Row(StartingRelicArmEvidence g0 = null, StartingRelicArmEvidence g1 = null, StartingRelicArmEvidence g2 = null) =>
                new StartingRelicPairedSeedObservation(7, "NEC", pol, Fp, false, false, true, null, null,
                    g0 ?? Arm("NEC", pol, 7, false, new string[0], k), g1 ?? Arm("NEC", pol, 7, false, new[] { "RD17-N03" }, k), g2 ?? Arm("NEC", pol, 7, true, new[] { "RD17-S01" }, k));
            Assert.That(Engine.VerifyStartingRelicEvidence(Row()), Is.Empty);
            Assert.That(Engine.VerifyStartingRelicEvidence(Row(g0: Arm("NEC", pol, 7, false, new[] { "RD17-S01" }, k))), Is.EqualTo(new[] { "G0_STARTING_RELIC_MISMATCH" }));
            Assert.That(Engine.VerifyStartingRelicEvidence(Row(g1: Arm("NEC", pol, 7, false, new[] { "RD17-B01" }, k))), Is.EqualTo(new[] { "G1_STARTING_RELIC_MISMATCH" }));
            Assert.That(Engine.VerifyStartingRelicEvidence(Row(g2: Arm("NEC", pol, 7, true, new[] { "RD17-S02" }, k))), Is.EqualTo(new[] { "G2_STARTING_RELIC_MISMATCH" }));
            Assert.That(Engine.VerifyStartingRelicEvidence(Row(g0: Arm("NEC", pol, 8, false, new string[0], k))), Does.Contain("G0_BELONGS_TO_ANOTHER_PAIR"));
            Assert.That(Engine.VerifyStartingRelicEvidence(Row(g0: Arm("NEC", pol, 7, true, new string[0], k))), Is.EqualTo(new[] { "G0_OUTCOME_DIFFERS_FROM_RUN" }));
            Assert.That(Engine.VerifyStartingRelicEvidence(Row(g0: Arm("NEC", pol, 7, false, new string[0], k, settings: "T"))), Is.EqualTo(new[] { "ARMS_RAN_WITH_DIFFERENT_SETTINGS" }));
            Assert.That(Engine.VerifyStartingRelicEvidence(Row(g0: Arm("NEC", pol, 7, false, new string[0], k, source: OfficialRunSourceKind.PreparedTestFixture))), Is.EqualTo(new[] { "G0_NOT_A_NATURAL_BOT_RUN" }));
        }

        [Test]
        public void RelativeCi_IncludesTheUncertaintyOfTheEstimatedMean()
        {
            // 클래스마다 시드가 달라 독립이다. n=100, 차이 1이 절반·0이 절반 → Δ=0.5, s²=25/99, SE=√(25/99)/10.
            var rows = Classes.SelectMany((c, k) => Enumerable.Range(0, 100).Select(i =>
                new StartingRelicPairedSeedObservation(k * 1000 + i, c, OfficialStrategyPolicyIds.Tempo, Fp, false, false, i < 50))).ToArray();
            var r = Engine.EvaluateStartingRelicPaired(rows);
            double se = Math.Sqrt(25.0 / 99.0) / 10.0;
            // Var = (100/M)² · SE² · ((3/4)² + 3·(1/4)²) = (100/M)² · SE² · 3/4. 평균을 상수로 보면 3/4가 1이 된다.
            double half = WilsonInterval.Z95 * 100.0 / 0.5 * se * Math.Sqrt(0.75);
            foreach (var c in r.Classes)
            {
                Assert.That(c.RelativePercent, Is.EqualTo(100.0));
                Assert.That(c.RelativeCiUpper.Value - 100.0, Is.EqualTo(half).Within(1e-9));
                Assert.That(100.0 - c.RelativeCiLower.Value, Is.EqualTo(half).Within(1e-9));
            }
            // 두 독립 클래스의 비율: SE(R) = R·√2·SE/Δ
            Assert.That(r.RatioCiUpper.Value, Is.EqualTo(1.0 + WilsonInterval.Z95 * Math.Sqrt(2.0) * se / 0.5).Within(1e-9));
            Assert.That(r.IsProvisionalCiSatisfied, Is.False);
        }

        [Test]
        public void RealRuns_RecordTheRelicTheyStartedWith()
        {
            var sim = new OfficialCoreSimulator(_catalog);
            foreach (string cls in Classes)
            {
                sim.RunWithTelemetry(new OfficialSimRequest { ClassId = cls, Seed = 5, Scope = OfficialSimScope.UpToFloor, MaxFloor = 1 }, OfficialStrategyPolicies.CreateTempo(_catalog), out var t);
                Assert.That(t.StartingRelicIds, Is.EqualTo(new[] { Starter(cls) }));
            }
        }
    }
}
