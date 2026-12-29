using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using DarkLegion.Core;
using DarkLegion.Sim;
using NUnit.Framework;

namespace DarkLegion.Core.Tests
{
    /// <summary>IMP-063 EXEC-03 PM-F06~F09. 실제 Core 전투와 공식 자료에서 나온 값을, 손으로 센 기대값·전제를 뺀 대조와 견준다.</summary>
    [TestFixture]
    [Category("IMP_063")]
    [Category("IMP_063_EXEC03")]
    public sealed class Imp063Exec03DlHbeTests
    {
        private static OfficialProductCatalog _catalog;
        private static OfficialCoreSimulator _sim;
        private static DlHbeFullEvaluationReport _report;
        private static string _json;

        [OneTimeSetUp]
        public void Load()
        {
            _catalog = DesignDataFiles.LoadOfficial();
            _sim = new OfficialCoreSimulator(_catalog);
            _report = DlHbeEvaluator.EvaluateAllStaticGates(_catalog, _sim);
            _json = DlHbeEvaluator.ToCanonicalJson(_report);
        }

        // ---------- F06: 클래스 기믹이 실제로 일어났는가 ----------

        [TestCase("NEC", "Sacrifice")]
        [TestCase("ELE", "Fusion")]
        [TestCase("BEA", "Evolution")]
        [TestCase("HOL", "Revive")]
        public void F06_ClassGimmickOccursInCoreAndDisappearsWithoutItsPrerequisite(string classId, string gimmick)
        {
            var done = DlHbeEvaluator.EvaluateClassGimmick(_sim, classId);
            Assert.That(done.Gimmick, Is.EqualTo(gimmick));
            Assert.That(done.OccurrenceCount, Is.GreaterThan(0), done.Summary);
            Assert.That(done.Checks, Is.Not.Empty);
            Assert.That(done.Checks.Where(c => !c.Passed).Select(c => $"{c.Name}:{c.Expected}!={c.Actual}"), Is.Empty);

            var control = DlHbeEvaluator.EvaluateClassGimmick(_sim, classId, removePrerequisite: true);
            Assert.That(control.RanWithoutError, Is.True, "대조 전투도 정상으로 끝나야 '일어나지 않음'이 뜻을 갖는다");
            Assert.That(control.OccurrenceCount, Is.EqualTo(0));
            Assert.That(control.Verified, Is.False, "오류 없이 끝난 것만으로 기믹이 확인되면 안 된다");

            var profile = _report.HClass01.Classes.Single(c => c.ClassId == classId);
            Assert.That(profile.CoreLiveGimmickVerified, Is.True);
            Assert.That(new HClass01ClassProfileProbe(done, null).Verified, Is.False, "대조 전투가 없으면 확인이 아니다");
            Assert.That(new HClass01ClassProfileProbe(control, control).Verified, Is.False);
            Assert.That(new HClass01ClassProfileProbe(done, done).Verified, Is.False, "대조 전투에서도 일어났다면 전제가 원인이라 할 수 없다");
        }

        /// <summary>실제 프로필의 판정식을 그대로 쓴다. 근거 두 개만 바꾼다.</summary>
        private sealed class HClass01ClassProfileProbe
        {
            public bool Verified { get; }
            public HClass01ClassProfileProbe(HClass01GimmickEvidence gimmick, HClass01GimmickEvidence control)
            {
                var ctor = typeof(HClass01ClassProfile).GetConstructors().Single();
                var args = ctor.GetParameters().Select(p =>
                    p.Name == "gimmick" ? gimmick : p.Name == "gimmickNegativeControl" ? control
                    : p.ParameterType.IsValueType ? Activator.CreateInstance(p.ParameterType) : null).ToArray();
                Verified = ((HClass01ClassProfile)ctor.Invoke(args)).CoreLiveGimmickVerified;
            }
        }

        // ---------- F06: 편성 25종 실제 전투 ----------

        [Test]
        public void F06_AllEncountersRunInCoreWithOneKillPerEnemyEntity()
        {
            var runs = _report.HEncounter01.LiveRuns;
            Assert.That(runs.Select(r => r.EncounterId), Is.EquivalentTo(_catalog.Combat.Encounters.Select(e => e.Id)));
            Assert.That(runs.Count, Is.EqualTo(25));
            Assert.That(runs.Where(r => !r.RanWithoutError).Select(r => r.EncounterId), Is.Empty);
            Assert.That(runs.All(r => r.KillsAreUniquePerEntity && r.Kills.Count == r.K), Is.True);
            Assert.That(runs.Sum(r => r.K), Is.GreaterThan(25), "처치가 거의 없으면 위 확인이 비어 있는 것이다");
            foreach (var win in runs.Where(r => r.Outcome == "Victory"))
                Assert.That(win.K, Is.GreaterThanOrEqualTo(_catalog.Combat.Encounter(win.EncounterId).EnemyIds.Count), win.EncounterId);
            foreach (var r in runs)
            {
                var row = _report.HEncounter01.Encounters.Single(e => e.EncounterId == r.EncounterId);
                Assert.That(r.ObservedInteractions.Concat(r.UnobservedInteractions), Is.EquivalentTo(row.InteractionFlags), r.EncounterId);
            }
            string[] ObservedIn(string id) => runs.Single(r => r.EncounterId == id).ObservedInteractions.ToArray();
            Assert.That(ObservedIn("ENC.F3.E1"), Does.Contain("CurseCreate:CUR_001"));
            Assert.That(ObservedIn("ENC.F4.E1"), Does.Contain("FloorDebuff:FD.CRUSADE_PRESSURE"));
            Assert.That(ObservedIn("ENC.F2.N3"), Does.Contain("StatusOnHit:Poison"), "적이 건 상태의 원천이 적으로 관측돼야 한다");
            Assert.That(runs.Any(r => r.UnobservedInteractions.Count > 0), Is.True, "보지 못한 상호작용을 본 것으로 적지 않는다");
        }

        // ---------- F06: 경계 상태에 다음 라운드의 시작 효과가 섞이지 않는다 ----------

        [Test]
        public void F06_HorizonIsTheEndOfThatRoundNotTheStartOfTheNext()
        {
            foreach (var r in _report.HEncounter01.LiveRuns.Where(r => r.Outcome == "Unfinished")) Assert.That(r.Rounds, Is.EqualTo(10), r.EncounterId);

            // 카드를 쓰지 않으면 자원이 0이고, 같은 전투의 긴 경계를 따라가도 앞 경계의 값은 그대로여야 한다.
            var pass = Path(1, 3, "RD15_C_NEC_SM01", DlHbeEvaluator.BudgetPathKind.Pass);
            Assert.That((pass.Resource.CCr, pass.Resource.CCard), Is.EqualTo((0, 0)));

            // 엄폐 Shield 4는 라운드가 끝날 때 사라진다. 경계 h=1의 S_def에 남아 있으면 종료 처리 전 상태를 읽은 것이다.
            OfficialBattleTelemetry tel = RunScripted(maxTurns: 1, cardIds: new[] { "RD15_C_NEC_SM01", "RD15_C_COM_SS02" });
            Assert.That(tel.LastRoundEnd, Is.Not.Null);
            Assert.That(tel.LastRoundEnd.Round, Is.EqualTo(1));
            Assert.That(tel.LastRoundEnd.Alive, Is.GreaterThan(0));
            Assert.That(tel.LastRoundEnd.SDef, Is.LessThanOrEqualTo(6 * tel.LastRoundEnd.Alive), "해골 병사의 최대 HP 6만 남아야 한다");
        }

        private OfficialBattleTelemetry RunScripted(int maxTurns, string[] cardIds)
        {
            var policy = new CardOrderPolicy(cardIds);
            _sim.RunScenarioBattle(new OfficialBattleSimRequest
            {
                ClassId = "NEC", EncounterId = "ENC.F1.N1", RunSeed = 2026L, BattleSeed = 2026, MaxBattleTurnsSafetyLimit = maxTurns, MaxActionsPerTurnSafetyLimit = 100
            }, policy, run => { }, out var telemetry);
            return telemetry.Battles.Single();
        }

        [Test]
        public void F04_TrapRoundsComeFromTheRoundTheTrapActuallyFired()
        {
            const string bear = "RD15_C_COM_TR01";
            _sim.RunScenarioBattle(new OfficialBattleSimRequest
            {
                ClassId = "BEA", EncounterId = "ENC.F1.B1", RunSeed = 2026L, BattleSeed = 2026, MaxBattleTurnsSafetyLimit = 3, MaxActionsPerTurnSafetyLimit = 100
            }, new CardOrderPolicy(new[] { bear }, onlyTurn: 2), run => DlHbeEvaluator.ReplaceDeck(run, Enumerable.Repeat(bear, 10).ToArray()), out var telemetry);
            var traps = telemetry.Battles.Single().Traps;
            Assert.That(traps, Is.Not.Empty);
            Assert.That(traps.Select(t => t.InstalledRound).Distinct(), Is.EqualTo(new[] { 2 }));
            var fired = traps.Where(t => t.FiredRound.HasValue).ToArray();
            Assert.That(fired, Is.Not.Empty);
            Assert.That(fired.All(t => t.FiredRound >= 2), Is.True, "2라운드에 설치한 함정이 1라운드에 발동할 수 없다");
        }

        private sealed class CardOrderPolicy : IOfficialSimulationPolicy
        {
            private readonly string[] _cards;
            private readonly int? _onlyTurn;
            public CardOrderPolicy(string[] cards, int? onlyTurn = null) { _cards = cards; _onlyTurn = onlyTurn; }
            public string PolicyId => "test-card-order";
            public string PolicyVersion => "1";
            public void BeginRun(OfficialSimRunContext context) { }
            public void BeginBattle(OfficialSimBattleContext context) { }
            public OfficialSimCommand SelectCommand(OfficialSimState state, IReadOnlyList<OfficialSimCommand> legal) =>
                (state.Battle != null && _onlyTurn.HasValue && state.Battle.Turn != _onlyTurn ? new string[0] : _cards).Select(id => legal.FirstOrDefault(c => c.Kind == OfficialSimCommandKind.PlayCard && c.CardId == id)).FirstOrDefault(c => c != null)
                ?? legal.FirstOrDefault(c => c.Kind == OfficialSimCommandKind.EndTurn) ?? legal.First(c => c.Kind != OfficialSimCommandKind.Forfeit);
        }

        // ---------- §16: 새 관측 경로가 전투를 바꾸지 않는다 ----------

        [TestCase("NEC")]
        [TestCase("ELE")]
        [TestCase("BEA")]
        [TestCase("HOL")]
        public void S16_AttachingTheObserverChangesNothingInAnyOfficialEncounter(string classId)
        {
            int enemyStatuses = 0, relicTriggers = 0;
            foreach (var encounter in _catalog.Combat.Encounters)
            {
                OfficialBattleSimRequest Request() => new OfficialBattleSimRequest
                {
                    ClassId = classId, EncounterId = encounter.Id, RunSeed = 2026L, BattleSeed = 2026, MaxBattleTurnsSafetyLimit = 12, MaxActionsPerTurnSafetyLimit = 100
                };
                var bare = _sim.RunBattle(Request(), OfficialStrategyPolicies.CreateSynergy(_catalog));
                var observed = _sim.RunBattleWithTelemetry(Request(), OfficialStrategyPolicies.CreateSynergy(_catalog), out var telemetry);
                string label = classId + "/" + encounter.Id;
                Assert.That(OfficialStateComparer.CompareSimResults(bare, observed, requireBoundaryStates: false).Differences, Is.Empty, label);
                Assert.That(observed.FinalStateHash, Is.EqualTo(bare.FinalStateHash), label);
                Assert.That(observed.CommandTrace, Is.EqualTo(bare.CommandTrace), label);
                Assert.That(observed.Battles[0].BattleRngConsumed, Is.EqualTo(bare.Battles[0].BattleRngConsumed), label);
                Assert.That(EventsOf(observed), Is.EqualTo(EventsOf(bare)), label);
                enemyStatuses += telemetry.Battles[0].EnemyAppliedStatuses.Count;
                relicTriggers += telemetry.Battles[0].RelicTriggerCounts.Values.Sum();
            }
            Assert.That(enemyStatuses, Is.GreaterThan(0), "새 관측 경로가 실제로 지나갔어야 비교가 뜻을 갖는다");
            Assert.That(relicTriggers, Is.GreaterThan(0));
        }

        private static string[] EventsOf(OfficialSimResult result) => result.Battles[0].EventLog.Events
            .Select(e => $"{e.EventIndex}|{e.Kind}|{e.Source}|{e.ActorEntitySequence}|{e.TargetEntitySequence}|{e.CardInstanceId}|{e.DeltaValue}|{e.AfterValue}|{e.DetailCode}|{e.ResolutionReason}").ToArray();

        // ---------- F07: 예산은 경계까지의 누적이다 ----------

        private static DlHbeBudgetCandidate Path(int horizon, int budget, string card, DlHbeEvaluator.BudgetPathKind kind, string encounter = "ENC.F1.N1") =>
            DlHbeEvaluator.RunBudgetCorePath(_sim, "NEC", encounter, 2026L, 2026, horizon, budget, card, kind);

        [Test]
        public void F07_SameFirstTurnSpendButDifferentCumulativeSpend()
        {
            var kind = DlHbeEvaluator.BudgetPathKind.BanCheapestFirst;
            const string card = "RD15_C_NEC_SM01";
            var h1 = Path(1, 3, card, kind);
            var h5 = Path(5, 3, card, kind);
            var h10 = Path(10, 3, card, kind);
            Assert.That(h1.Resource.CCr, Is.EqualTo(1), "1턴에 쓴 양은 세 경계가 같다");
            Assert.That(h5.Resource.CCr, Is.GreaterThan(h1.Resource.CCr));
            Assert.That(h10.Resource.CCr, Is.GreaterThan(h5.Resource.CCr));
            Assert.That(h10.Resource.CCard, Is.GreaterThan(h1.Resource.CCard));
        }

        [Test]
        public void F07_EveryRealPathStaysWithinTheCumulativeBudgetAndStartsFromOneState()
        {
            // 보스전은 10라운드 가까이 이어져, 1턴 뒤의 지출을 세지 않으면 예산을 넘는다.
            foreach (string encounter in new[] { "ENC.F1.N1", "ENC.F1.B1" })
            foreach (int budget in new[] { 1, 3, 6 })
            {
                var paths = (from h in HCombat01Result.OfficialHorizons
                             from DlHbeEvaluator.BudgetPathKind k in Enum.GetValues(typeof(DlHbeEvaluator.BudgetPathKind))
                             select Path(h, budget, "RD15_C_NEC_SM01", k, encounter)).ToArray();
                Assert.That(paths.Where(p => p.Resource.CCr > budget).Select(p => p.PathId), Is.Empty);
                Assert.That(paths.Max(p => p.Resource.CCr), Is.EqualTo(budget), "예산을 다 쓰는 경로가 있어야 상한 확인이 뜻을 갖는다");
                Assert.That(paths.Select(p => p.InitialStateHash).Distinct().Count(), Is.EqualTo(1));
                Assert.That(paths[0].InitialStateHash, Is.Not.Empty);
            }
        }

        private static DlHbeBudgetCandidate Candidate(string id, bool target, int h = 1, DlHbeOutcomeRank res = DlHbeOutcomeRank.Ongoing,
            int dOff = 5, int k = 1, int sDef = 5, int alive = 2, int sPl = 50, int cCr = 2, int cCard = 2) =>
            new DlHbeBudgetCandidate(id, h, true, target, new DlHbePerformanceVector(res, dOff, k, sDef, alive, sPl), new DlHbeResourceVector(cCr, cCard));

        [Test]
        public void F07_OverBudgetCandidateIsNotCompared()
        {
            var result = DlHbeEvaluator.EvaluateHBudget01("T", 3, new[]
            {
                Candidate("allow", true), Candidate("over", true, dOff: 99, cCr: 4), Candidate("ban", false)
            }, isExhaustiveSearch: false, horizons: new[] { 1 });
            Assert.That(result.AllowFrontiersByHorizon[1].Nondominated.Select(c => c.PathId), Is.EquivalentTo(new[] { "allow", "ban" }), "allow는 c를 써도 된다는 뜻이라 c를 안 쓴 경로도 후보다");
        }

        [Test]
        public void F07_StaticReportUsesOfficialHorizonsIncludingTenAndDisclosesLimitedSearch()
        {
            var b = _report.HBudget01;
            Assert.That(b.AllowFrontiersByHorizon.Keys, Is.EquivalentTo(new[] { 1, 3, 5, 10 }));
            Assert.That(b.BanFrontiersByHorizon.Keys, Is.EquivalentTo(new[] { 1, 3, 5, 10 }));
            Assert.That(b.AllowFrontiersByHorizon.Values.Concat(b.BanFrontiersByHorizon.Values).All(f => f.Nondominated.Count > 0), Is.True);
            Assert.That(b.IsExhaustiveSearch, Is.False);
            Assert.That(b.CompletenessDisclosure, Does.Contain("NOT an exhaustive search"));
        }

        [TestCase("DOff")]
        [TestCase("K")]
        [TestCase("SDef")]
        [TestCase("Alive")]
        [TestCase("SPl")]
        [TestCase("CCr")]
        [TestCase("CCard")]
        public void F07_EachOfSevenComponentsAloneDecidesDominanceAndLoss(string component)
        {
            var control = Candidate("ban", false, h: 1);
            DlHbeBudgetCandidate Worse(bool target, int h) => Candidate("worse", target, h,
                dOff: component == "DOff" ? 4 : 5, k: component == "K" ? 0 : 1, sDef: component == "SDef" ? 4 : 5, alive: component == "Alive" ? 1 : 2,
                sPl: component == "SPl" ? 49 : 50, cCr: component == "CCr" ? 3 : 2, cCard: component == "CCard" ? 3 : 2);

            Assert.That(DlHbeEvaluator.IsInferiorOrPrepays(Worse(true, 1), control), Is.True);
            Assert.That(DlHbeEvaluator.IsInferiorOrPrepays(Candidate("same", true), control), Is.False);

            // 한 성분만 못한 후보는 경계 전선에서 빠지고, 그 성분 때문에 h=1이 손실 경계가 된다.
            var result = DlHbeEvaluator.EvaluateHBudget01("T", 5, new[]
            {
                Worse(true, 1), control, Candidate("allow3", true, 3), Candidate("ban3", false, 3), Candidate("base", false, 3, dOff: 4)
            }, isExhaustiveSearch: false, horizons: new[] { 1, 3 });
            Assert.That(result.HLoss, Is.EqualTo(1));
            Assert.That(result.HPay, Is.EqualTo(3));

            var frontier = DlHbeEvaluator.EvaluateHBudget01("T", 5, new[] { Candidate("best", true), Worse(true, 1), control },
                isExhaustiveSearch: false, horizons: new[] { 1 }).AllowFrontiersByHorizon[1];
            Assert.That(frontier.Nondominated.Select(c => c.PathId), Is.EquivalentTo(new[] { "best", "ban" }));
        }

        [Test]
        public void F07_WinIsNotALossEvenWhenItCostsMore()
        {
            var win = Candidate("win", true, res: DlHbeOutcomeRank.Win, dOff: 1, cCr: 3);
            Assert.That(DlHbeEvaluator.IsInferiorOrPrepays(win, Candidate("ban", false)), Is.False);
            Assert.That(DlHbeEvaluator.IsInferiorOrPrepays(Candidate("ban", false), win), Is.True);
        }

        [Test]
        public void F07_SynergyDeltaIsRecomputedFromFourRealPaths()
        {
            var syn = _report.HSynergy01;
            Assert.That(syn.IsDefined, Is.True, syn.UndefinedReason);
            Assert.That(syn.CardA, Is.Not.EqualTo(syn.CardB));
            Assert.That(syn.Horizon, Is.EqualTo(3));
            Assert.That(syn.InteractionCCr, Is.EqualTo(0), "비용이 바뀌는 상호작용이 없으면 네 경로의 지불 차분은 0이다");
            Assert.That(syn.InteractionCCard, Is.EqualTo(0));
        }

        // ---------- F07: H-SYNERGY-02 실행 중 상한 ----------

        [Test]
        public void F07_RuntimeCapsWerePushedPastTheirLimits()
        {
            var caps = _report.HSynergy02.CapObservations.ToDictionary(c => c.CapId);
            Assert.That(caps.Keys, Is.EquivalentTo(new[]
            {
                "HAND", "ALLY_FIELD_SLOTS", "INSTALLED_TRAPS", "SHIELD", "BURN", "POISON", "ACTION_QUEUE", "TRIGGER_DEPTH", "EXECUTE_PER_PROCESS", "STARTER_RELIC_PER_COMBAT"
            }));
            Assert.That(caps.Values.Where(c => c.Attempted <= c.OfficialLimit).Select(c => c.CapId), Is.Empty);
            Assert.That(caps.Values.Where(c => c.ObservedMaximum != c.OfficialLimit).Select(c => c.CapId), Is.Empty);
            Assert.That(caps.Values.Where(c => c.MustEmergencyStop).All(c => c.EmergencyStopped), Is.True);
            Assert.That(caps.Values.Count(c => c.MustEmergencyStop), Is.EqualTo(3));
            Assert.That(_report.HSynergy02.RuntimeCapViolations, Is.Empty);
            Assert.That(_report.HSynergy02.StarterRelicSelfRecursionBlocked, Is.True);
        }

        [Test]
        public void F07_CapViolationsAreDetected()
        {
            var found = DlHbeEvaluator.FindCapViolations(new[]
            {
                new HSynergy02CapObservation("OK", 4, 5, 4, "t"),
                new HSynergy02CapObservation("OVER", 4, 5, 5, "t"),
                new HSynergy02CapObservation("SHORT", 4, 4, 4, "t"),
                new HSynergy02CapObservation("RUNAWAY", 32, 33, 32, "t", mustEmergencyStop: true, emergencyStopped: false)
            });
            Assert.That(found, Is.EqualTo(new[] { "CAP_EXCEEDED:OVER=5>4", "CAP_NOT_EXERCISED:SHORT(attempted=4,limit=4)", "CHAIN_NOT_STOPPED:RUNAWAY" }));
            var unmeasured = new HSynergy02Result(192, new string[0], new string[0], new string[0], new string[0], new string[0]);
            Assert.That(unmeasured.OfficialHandLimit, Is.Null, "관측하지 않은 상한을 공식 값으로 채우지 않는다");
            Assert.That(unmeasured.StarterRelicSelfRecursionBlocked, Is.False);
        }

        // ---------- F08-A: RD-15 F-1 ----------

        // RD-15 F-1 예시값 (E51 기준 B)
        [TestCase(6, 4, 0, 15.0)]
        [TestCase(5, 4, 0, 13.75)]
        [TestCase(7, 3, 0, 13.75)]
        [TestCase(6, 3, 0, 12.5)]
        [TestCase(7, 2, 0, 11.25)]
        [TestCase(6, 2, 0, 10.0)]
        [TestCase(13, 5, 1, 30.3125)]
        public void F08_F1MetricMatchesTheOfficialFormula(int hp, int atk, int def, double expected)
        {
            var row = new DataRow(new Dictionary<string, object> { { "hp", (double)hp }, { "atk", (double)atk }, { "def", (double)def } });
            var (num, den, n, l) = DlHbeEvaluator.F1Of(row, 5, 1);
            Assert.That(1.25 * num / den, Is.EqualTo(expected).Within(1e-12));
            Assert.That(n, Is.EqualTo((int)Math.Ceiling(hp / (double)(5 - def))));
            Assert.That(l, Is.EqualTo(n * Math.Max(1, atk - 1)));
        }

        [Test]
        public void F08_F1DominanceIsCompleteAndSeparateFromTheGate()
        {
            var pairs = _report.HStat02.F1FormulaDominance;
            // 기대 개수는 같은 공식 자료를 별도 언어(정확 분수)로 다시 계산한 값이다.
            Assert.That(pairs.Count(p => p.Comparison == "Traitless"), Is.EqualTo(11));
            Assert.That(pairs.Count(p => p.Comparison == "Contextual"), Is.EqualTo(32));
            var monsters = _catalog.Raw.Schema.RowsOf(SchemaTableNames.AllyMonsterDef).ToDictionary(r => r.Str("id"));
            foreach (var p in pairs)
            {
                Assert.That(p.DominatorMonsterId, Is.Not.EqualTo(p.DominatedMonsterId));
                Assert.That(pairs.Any(q => q.DominatorMonsterId == p.DominatedMonsterId && q.DominatedMonsterId == p.DominatorMonsterId), Is.False);
                Assert.That(monsters[p.DominatorMonsterId].Str("classId"), Is.EqualTo(monsters[p.DominatedMonsterId].Str("classId")));
            }
            Assert.That(_report.Gates.Single(g => g.Gate == DlHbeGateId.G1).Note, Does.Contain("reference only"));
        }

        // ---------- F08-B: 철 파편 41종 ----------

        [Test]
        public void F08_IronShardHasExactly41EligibleCards()
        {
            string[] expected = ("HOL_SS01 HOL_SK01 HOL_SK05 HOL_SK06 HOL_SK07 HOL_SK08 HOL_HK01 HOL_RK03 HOL_RK04 "
                + "BEA_SS01 BEA_SK02 BEA_SK05 BEA_SK08 BEA_GK02 BEA_GK05 BEA_GK07 ELE_SS01 ELE_SK02 ELE_SK03 ELE_SK07 ELE_SK08 ELE_GK07 "
                + "NEC_SK01 NEC_SK06 NEC_GK06 NEC_GK08 COM_SS02 G04 G15 G18 COM_TR02 "
                + "NEC_NM13 ELE_NM06 ELE_NM11 ELE_NM12 ELE_TP03 ELE_FS02 ELE_FS06 BEA_NM06 HOL_TP03 G10").Split(' ').Select(x => "RD15_C_" + x).ToArray();
            Assert.That(expected.Length, Is.EqualTo(41));
            var found = _report.HRelic01.IronShardCards;
            Assert.That(found.Select(c => c.CardId), Is.EquivalentTo(expected));
            Assert.That(found.Count(c => c.Source == "MonsterOnSummon"), Is.EqualTo(10));
            Assert.That(found.Where(c => c.Source == "Trap").Select(c => c.CardId), Is.EqualTo(new[] { "RD15_C_COM_TR02" }));
            Assert.That(found.All(c => !string.IsNullOrEmpty(c.EffectId)), Is.True);
            Assert.That(Relic("RD17-N05").EligibleCardIds, Is.EquivalentTo(expected));
        }

        // ---------- F08-C·D: 유물별 적격 기회 ----------

        private static HRelic01Entry Relic(string id) => _report.HRelic01.Relics.Single(r => r.RelicId == id);

        [Test]
        public void F08_RelicOpportunitiesAreCountedPerRelic()
        {
            var starter = new[] { "RD17-S01", "RD17-S02", "RD17-S03", "RD17-S04" };
            foreach (string id in starter) Assert.That(Relic(id).EligibleOfficialCardCount, Is.InRange(1, 48), id + ": 전체 카드 수가 아니다");
            Assert.That(Relic("RD17-S02").EligibleCardIds, Is.EqualTo(new[] { "RD15_C_ELE_GK01", "RD15_C_ELE_GK02", "RD15_C_ELE_GK03", "RD15_C_ELE_GK04", "RD15_C_ELE_SS01" }));
            Assert.That(Relic("RD17-S03").EligibleCardIds.Count(c => c.Contains("_TR")), Is.EqualTo(6));
            Assert.That(Relic("RD17-N02").EligibleCardIds, Has.None.EqualTo("CUR_002").And.None.EqualTo("CUR_004"));
            Assert.That(Relic("RD17-N06").EligibleCardIds, Has.None.EqualTo("RD15_C_HOL_SK06"), "Poison을 지우는 카드는 거는 카드가 아니다");
            Assert.That(Relic("RD17-B03").EligibleEnemyIds, Is.EqualTo(new[] { "RD16-B3", "RD16-L3" }));
            Assert.That(Relic("RD17-B04").EligibleEnemyIds, Is.EqualTo(new[] { "RD16-B5" }));
            foreach (string id in new[] { "RD17-N01", "RD17-N08" })
            {
                Assert.That(Relic(id).EligibleCardIds, Is.Null, id);
                Assert.That(Relic(id).EligibleEnemyIds, Is.Null, id);
            }
            Assert.That(_report.HRelic01.Relics.All(r => !string.IsNullOrEmpty(r.EligibilityGround) && !string.IsNullOrEmpty(r.OpportunityUnit)), Is.True);
        }

        [Test]
        public void F08_RelicHorizonBoundsFollowDataOrStayUnmeasured()
        {
            Assert.That((Relic("RD17-N01").HorizonMinTotal, Relic("RD17-N01").HorizonMaxTotal), Is.EqualTo(((int?)100, (int?)100))); // 25전투 × 4
            foreach (string id in new[] { "RD17-N04", "RD17-N05" })
            {
                Assert.That(Relic(id).HorizonMaxTotal, Is.Null, id + ": 전투당 라운드 수를 재지 않았다");
                Assert.That(Relic(id).HorizonStatus, Does.Contain("UNMEASURED"));
            }
            Assert.That(Relic("RD17-N08").EffectAmount, Is.EqualTo(0), "효과량이 없는 유물을 1로 채우지 않는다");
            Assert.That(Relic("RD17-N08").EligibleOpportunityWindows, Is.EqualTo(4));
            Assert.That(Relic("RD17-B04").EligibleOpportunityWindows, Is.EqualTo(1));
            Assert.That(Relic("RD17-B04").HorizonMaxTotal, Is.EqualTo(4));
            Assert.That(Relic("RD17-B03").EligibleOpportunityWindows, Is.EqualTo(2));
        }

        // ---------- F08-E: NBP4 순서와 Δ=0 ----------

        [Test]
        public void F08_Nbp4OrderIsReadFromARealBattleAndReversedOrderIsRejected()
        {
            var order = DlHbeEvaluator.ObserveBattleStartSources(_sim);
            Assert.That(order, Is.EqualTo(new[] { BattleMeasurementSourceKind.FloorDebuff, BattleMeasurementSourceKind.NodeBuff, BattleMeasurementSourceKind.Relic }));
            Assert.That(DlHbeEvaluator.FindNbp4Violations(order), Is.Empty);
            Assert.That(DlHbeEvaluator.FindNbp4Violations(order.Reverse()), Is.Not.Empty);
            Assert.That(DlHbeEvaluator.FindNbp4Violations(order.Take(2)), Is.EqualTo(new[] { "NBP4_STAGE_NOT_OBSERVED:Relic" }));
            Assert.That(DlHbeEvaluator.FindNbp4Violations(new BattleMeasurementSourceKind[0]).Count, Is.EqualTo(3));
        }

        [Test]
        public void F08_DeltaZeroDoesNotConsumeTheRoundLimit()
        {
            Assert.That(DlHbeEvaluator.ObserveDeltaZeroTriggers(_sim), Is.EqualTo(new[] { 0, 1, 1 }));
            HRelic01Result With(params int[] counts) => new HRelic01Result(192, 25, null, null, counts, null, null);
            Assert.That(With(0, 1, 1).DeltaZeroLimitNonConsumptionVerified, Is.True);
            Assert.That(With(0, 0, 0).DeltaZeroLimitNonConsumptionVerified, Is.False, "Δ=0이 한도를 써 버린 경우");
            Assert.That(With(0, 1, 2).DeltaZeroLimitNonConsumptionVerified, Is.False, "한도가 없는 경우");
            Assert.That(With().Nbp4OrderVerified, Is.False, "관측이 없으면 확인이 아니다");
        }

        // ---------- F08-F: 휴식·이벤트 ----------

        private static HEcon01EventOutcome[] Events(int floor, int gold, int hp, int maxHp, int deck = 10) =>
            DlHbeEvaluator.EvaluateEventOutcomes(_catalog, floor, gold, hp, maxHp, deck).ToArray();

        [Test]
        public void F08_EventTransitionsCoverEveryOptionWithCostGainAndProbability()
        {
            var all = Events(2, 88, 60, 80);
            Assert.That(all.Select(e => e.EventId).Distinct().Count(), Is.EqualTo(8));
            Assert.That(all.GroupBy(e => e.EventId).All(g => g.Select(e => e.Option).Distinct().Count() == 3), Is.True);
            // 중간 선택은 플레이어가 고르므로 확률을 나누지 않는다. 분기 확률만 합이 1이다.
            foreach (var g in all.GroupBy(e => (e.EventId, e.Option)))
                Assert.That(g.GroupBy(e => e.Path.Split(new[] { "/choice" }, StringSplitOptions.None)[0]).Sum(b => b.First().Probability), Is.EqualTo(1.0).Within(1e-12), g.Key.ToString());

            HEcon01EventOutcome One(string id, int option, string path = "") => all.Single(e => e.EventId == id && e.Option == option && e.Path == path);
            Assert.That(One("EVT_BLOOD_ALTAR", 1).HpDelta, Is.EqualTo(-8));
            Assert.That(One("EVT_BLOOD_ALTAR", 1).NodeBuffsGained, Is.EqualTo(1));
            Assert.That(One("EVT_WANDER_MERCHANT", 1).GoldDelta, Is.EqualTo(-20));
            Assert.That(One("EVT_CURSED_CHEST", 1, "/branch1").Probability, Is.EqualTo(0.4).Within(1e-12));
            Assert.That(One("EVT_CURSED_CHEST", 1, "/branch1").CursesAdded, Is.EqualTo(new[] { "CUR_003" }));
            Assert.That(One("EVT_SOUL_PRISON", 1, "/branch2").SpecialBattleEncounterId, Is.EqualTo("ENC.F2.N3"));
            Assert.That(One("EVT_DEVIL_PACT", 1).MaxHpDelta, Is.EqualTo(-8));
            Assert.That(all.Where(e => e.RelicsGained + e.ClassCardsGained + e.NodeBuffsGained > 0).All(e => e.ResidualValue == null && e.ResidualValueNote.StartsWith("UNMEASURED")), Is.True);
        }

        [Test]
        public void F08_EventHealIsCappedAndCostConditionsDecideWhatIsOffered()
        {
            Assert.That(Events(2, 88, 75, 80).Single(e => e.EventId == "EVT_FORGOTTEN_SHRINE" && e.Option == 1).HpDelta, Is.EqualTo(5));
            Assert.That(Events(2, 88, 75, 80).Single(e => e.EventId == "EVT_FORGOTTEN_SHRINE" && e.Option == 1).HealRequested, Is.EqualTo(12));
            Assert.That(Events(1, 19, 60, 80).Single(e => e.EventId == "EVT_WANDER_MERCHANT" && e.Option == 1).Enabled, Is.False);
            Assert.That(Events(1, 20, 60, 80).Single(e => e.EventId == "EVT_WANDER_MERCHANT" && e.Option == 1).Enabled, Is.True);
            // 공식 조건은 '현재 HP 8 이상'이다. 정확히 8이면 고를 수 있고, 대가로 죽어 버프를 얻지 못한다.
            HEcon01EventOutcome Altar(int hp) => Events(2, 0, hp, 80).Single(e => e.EventId == "EVT_BLOOD_ALTAR" && e.Option == 1);
            Assert.That((Altar(7).Enabled, Altar(8).Enabled), Is.EqualTo((false, true)));
            Assert.That((Altar(8).Lethal, Altar(8).NodeBuffsGained), Is.EqualTo((true, 0)));
            Assert.That((Altar(9).Lethal, Altar(9).HpAfter, Altar(9).NodeBuffsGained), Is.EqualTo((false, 1, 1)));
        }

        [Test]
        public void F08_RestOptionsShowRequestActualAndResidual()
        {
            var full = DlHbeEvaluator.EvaluateRestOptions(_catalog, 1, 80, 80);
            Assert.That(full.Single(o => o.Option == "Heal").Enabled, Is.False);
            var hurt = DlHbeEvaluator.EvaluateRestOptions(_catalog, 1, 70, 80);
            Assert.That((hurt[0].HealRequested, hurt[0].ActualHeal, hurt[0].HpAfter), Is.EqualTo((24, 10, 80)));
            Assert.That(hurt.Where(o => o.Option == "NodeBuff").Select(o => o.ResidualCombats.Value).ToArray(), Is.EqualTo(new[] { 0.30, 1.05, 1.05, 1.00 }).Within(1e-12));
            Assert.That(hurt.Single(o => o.Option == "PurifyFloorDebuff").Enabled, Is.Null, "층 디버프 유무는 이 상태값으로 알 수 없다");
        }

        [Test]
        public void F08_DominatedEventOptionIsFoundOnlyWhenEveryOutcomeIsNoBetter()
        {
            var dominated = DlHbeEvaluator.FindDominatedEventOptions(Events(2, 88, 60, 80));
            Assert.That(dominated.Any(d => d.EventId == "EVT_CURSED_CHEST" && d.DominatedOption == 3 && d.DominatingOption == 2), Is.True);
            Assert.That(dominated.Any(d => d.EventId == "EVT_BLOOD_ALTAR"), Is.False);
            Assert.That(DlHbeEvaluator.FindDominatedEventOptions(Events(2, 88, 80, 80)).Any(d => d.EventId == "EVT_FORGOTTEN_SHRINE" && d.DominatingOption == 1), Is.False,
                "HP가 가득 차 있으면 회복은 그냥 떠나기를 이기지 못한다");
        }

        // ---------- F09: JSON이 내부 결과를 빠뜨리지 않는다 ----------

        [Test]
        public void F09_JsonDetailsMatchInternalResults()
        {
            using var doc = JsonDocument.Parse(_json);
            var root = doc.RootElement;
            Assert.That(root.GetProperty("contentFingerprint").GetString(), Is.EqualTo(_catalog.ContentFingerprint));
            var details = root.GetProperty("formulaDetails");
            Assert.That(details.EnumerateObject().Select(p => p.Name), Is.EquivalentTo(_report.FormulaCatalog.Select(f => f.FormulaId)));
            JsonElement Of(string id, string property) => details.GetProperty(id).GetProperty(property);

            var pairs = Of("H-STAT-01", "pairs");
            Assert.That(pairs.GetArrayLength(), Is.EqualTo(2500));
            int index = 0;
            foreach (var p in pairs.EnumerateArray())
            {
                var row = _report.HStat01.Pairs[index++];
                Assert.That((p.GetProperty("allyMonsterId").GetString(), p.GetProperty("enemyId").GetString(), p.GetProperty("dOut").GetInt32(), p.GetProperty("dIn").GetInt32()),
                    Is.EqualTo((row.AllyMonsterId, row.EnemyId, row.DOut, row.DIn)));
            }
            Assert.That(Of("H-STAT-02", "rows").GetArrayLength(), Is.EqualTo(_report.HStat02.EvaluatedRowCount));
            Assert.That(Of("H-STAT-02", "f1FormulaDominance").GetArrayLength(), Is.EqualTo(43));
            Assert.That(Of("H-BUDGET-01", "allowFrontiersByHorizon").EnumerateObject().Select(p => p.Name), Is.EqualTo(new[] { "1", "3", "5", "10" }));
            Assert.That(Of("H-BUDGET-01", "allowFrontiersByHorizon").GetProperty("10").GetProperty("nondominated").GetArrayLength(),
                Is.EqualTo(_report.HBudget01.AllowFrontiersByHorizon[10].Nondominated.Count));
            Assert.That(Of("H-BOSS-01", "bosses").EnumerateArray().Sum(b => b.GetProperty("steps").GetArrayLength()), Is.EqualTo(50));
            var relics = Of("H-RELIC-01", "relics");
            Assert.That(relics.GetArrayLength(), Is.EqualTo(16));
            var n05 = relics.EnumerateArray().Single(r => r.GetProperty("relicId").GetString() == "RD17-N05");
            Assert.That(n05.GetProperty("eligibleCardIds").GetArrayLength(), Is.EqualTo(41));
            Assert.That(n05.GetProperty("horizonMaxTotal").ValueKind, Is.EqualTo(JsonValueKind.Null), "미측정은 0이 아니라 null이다");
            Assert.That(Of("H-ENCOUNTER-01", "liveRuns").GetArrayLength(), Is.EqualTo(25));
            Assert.That(Of("H-SYNERGY-02", "capObservations").GetArrayLength(), Is.EqualTo(10));
            Assert.That(Of("H-ECON-01", "eventOutcomes").GetArrayLength(), Is.EqualTo(_report.HEcon01.EventOutcomes.Count));
        }

        [Test]
        public void F09_FormulaStatusesSeparateComputationFromVerdict()
        {
            var statuses = DlHbeEvaluator.DescribeFormulaStatuses(_report);
            Assert.That(statuses.Count, Is.EqualTo(17));
            Assert.That(statuses.Where(s => !s.Computed).Select(s => s.FormulaId), Is.EqualTo(new[] { "H-RUN-01" }), "런 표본 없이 만든 정적 보고다");
            Assert.That(statuses.Any(s => s.Judgeable), Is.False);
            Assert.That(statuses.All(s => s.GateVerdict == "NOT_DECLARED"), Is.True);
        }

        [Test]
        public void F09_IndependentRerunUnderAnotherCultureIsByteIdentical()
        {
            var before = Thread.CurrentThread.CurrentCulture;
            try
            {
                Thread.CurrentThread.CurrentCulture = new CultureInfo("de-DE");
                var sim = new OfficialCoreSimulator(DesignDataFiles.LoadOfficial());
                Assert.That(DlHbeEvaluator.ToCanonicalJson(DlHbeEvaluator.EvaluateAllStaticGates(sim.Catalog, sim)) == _json, Is.True);
            }
            finally { Thread.CurrentThread.CurrentCulture = before; }
        }

        [Test]
        public void F09_StatisticsJsonDoesNotDependOnInputOrder()
        {
            var plan = OfficialSeedPlan.CreateGrid("order", new[] { "NEC", "ELE", "BEA", "HOL" }, OfficialStrategyPolicyIds.All.ToArray(), new[] { 2026L },
                OfficialSimScope.SingleBattle, 1, OfficialSeedSetKind.TestOnly, isOfficialSeedSet: false);
            var runs = OfficialStatisticsRunner.ExecuteSeedPlan(plan, _sim).ToArray();
            string Json(IEnumerable<OfficialValidatedRunInput> inputs) => OfficialStatisticsEngine.ToCanonicalJson(
                OfficialStatisticsEngine.Evaluate(new OfficialStatisticsEvaluationRequest { RequestId = "order", Catalog = _catalog, SeedPlan = plan, Inputs = inputs.ToArray() }),
                includeNonDeterministicMetadata: false);
            Assert.That(runs.Length, Is.EqualTo(12));
            Assert.That(Json(runs.Reverse()) == Json(runs), Is.True);
        }

        // ---------- F09: 보고서가 내놓은 명령이 실제로 돌아간다 ----------

        [TestCase("battle", 1)]
        [TestCase("floor", 1)]
        [TestCase("full", 5)]
        public void F09_GeneratedReproductionCommandRunsAndReproducesTheSameBytes(string scope, int maxFloor)
        {
            string current = Directory.GetCurrentDirectory();
            try
            {
                Directory.SetCurrentDirectory(RepositoryRoot());
                string first = RunCli(new[] { "--imp063-report", "--mode", "stats", "--seed", "2026", "--count", "1", "--scope", scope, "--max-floor", maxFloor.ToString(CultureInfo.InvariantCulture) });
                string command;
                using (var doc = JsonDocument.Parse(first)) command = FindRecipe(doc.RootElement);
                Assert.That(command, Does.StartWith(Imp063ReportCli.CommandPrefix));
                string[] args = command.Substring(Imp063ReportCli.CommandPrefix.Length).Split(' ');
                Assert.That(args[Array.IndexOf(args, "--scope") + 1], Is.EqualTo(scope));
                Assert.That(RunCli(args) == first, Is.True, "같은 명령은 같은 바이트를 내야 한다");
            }
            finally { Directory.SetCurrentDirectory(current); }
        }

        [Test]
        public void F09_CliRejectsEnumScopeNames()
        {
            var error = new StringWriter();
            Assert.That(Imp063ReportCli.Run(new[] { "--imp063-report", "--mode", "stats", "--scope", "SingleBattle" }, new StringWriter(), error), Is.EqualTo(3));
            Assert.That(error.ToString(), Does.Contain("battle|floor|full"));
        }

        private static string RunCli(string[] args)
        {
            var output = new StringWriter();
            var error = new StringWriter();
            int code = Imp063ReportCli.Run(args, output, error);
            Assert.That(code, Is.EqualTo(0), error.ToString());
            return output.ToString();
        }

        private static string FindRecipe(JsonElement element)
        {
            if (element.ValueKind == JsonValueKind.String && element.GetString().StartsWith(Imp063ReportCli.CommandPrefix, StringComparison.Ordinal)) return element.GetString();
            var children = element.ValueKind == JsonValueKind.Object ? element.EnumerateObject().Select(p => p.Value)
                : element.ValueKind == JsonValueKind.Array ? element.EnumerateArray() : Enumerable.Empty<JsonElement>();
            return children.Select(FindRecipe).FirstOrDefault(x => x != null);
        }

        private static string RepositoryRoot()
        {
            var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
            while (dir != null && !Directory.Exists(System.IO.Path.Combine(dir.FullName, "DarkLegion", "OfficialCatalog"))) dir = dir.Parent;
            return dir?.FullName ?? throw new InvalidOperationException("저장소 루트를 찾지 못했습니다.");
        }
    }
}
