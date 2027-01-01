using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using DarkLegion.Core;
using DarkLegion.Sim;
using NUnit.Framework;
using Engine = DarkLegion.Sim.OfficialStatisticsEngine;

namespace DarkLegion.Core.Tests
{
    /// <summary>
    /// IMP-063 EXEC-06 PM-R01(관측 권위)·PM-R02(유물 발동 기회)의 반례와 정상 대조군.
    /// R01은 실제 공식 런 하나를 돌린 뒤 관측만 바꿔 모든 소비 경계가 막는지 본다. R02는 Core가 실제로 판정하는 전투를 움직인다.
    /// </summary>
    [TestFixture]
    [Category("IMP_063")]
    [Category("IMP_063_EXEC06")]
    public sealed class Imp063Exec06RootCauseTests
    {
        private const string Redeploy = "RD15_C_G07", Check = "RD15_C_COM_SS01", Cover = "RD15_C_COM_SS02", Filler = "RD15_C_NEC_SM01";

        private OfficialProductCatalog _catalog;
        private OfficialCoreSimulator _sim;
        private Sample _full, _shop;

        /// <summary>실제 공식 런 하나와 그 관측.</summary>
        private sealed class Sample
        {
            public OfficialSimRequest Request;
            public IOfficialSimulationPolicy Policy;
            public OfficialSimResult Result;
            public OfficialRunTelemetry Tel;
        }

        /// <summary>전투는 공식 정책대로 하고, 상점에서 카드 제거가 되면 제거한다. 자연 정책은 상점 제거를 고르지 않는다.</summary>
        private sealed class ShopRemovalPolicy : IOfficialSimulationPolicy
        {
            private readonly IOfficialSimulationPolicy _inner;
            public ShopRemovalPolicy(IOfficialSimulationPolicy inner) => _inner = inner;
            public string PolicyId => _inner.PolicyId;
            public string PolicyVersion => _inner.PolicyVersion;
            public void BeginRun(OfficialSimRunContext context) => _inner.BeginRun(context);
            public void BeginBattle(OfficialSimBattleContext context) => _inner.BeginBattle(context);
            public OfficialSimCommand SelectCommand(OfficialSimState state, IReadOnlyList<OfficialSimCommand> legal) =>
                legal.FirstOrDefault(c => c.Kind == OfficialSimCommandKind.ShopRemoveCard) ?? _inner.SelectCommand(state, legal);
        }

        [OneTimeSetUp]
        public void OneTimeSetUp()
        {
            _catalog = DesignDataFiles.LoadOfficial();
            _sim = new OfficialCoreSimulator(_catalog);
            _full = Run("NEC", 2026L, OfficialStrategyPolicies.CreateTempo(_catalog));
            _shop = Run("BEA", 2026L, new ShopRemovalPolicy(OfficialStrategyPolicies.CreateSurvive(_catalog)));
            // 전제: 반례가 빈 목록을 비교하다 통과하지 않도록 관측 종류가 실제로 모두 들어 있어야 한다.
            foreach (string route in new[] { "BattleReward", "SpecialEventReward", "Shop", "Event" })
                Assert.That(_full.Tel.CardAcquisitions.Select(a => a.Route), Does.Contain(route));
            Assert.That(_full.Tel.CardRemovals.Select(r => r.Route), Does.Contain("Event"));
            Assert.That(_full.Tel.Events.Count(e => e.SelectedOption.HasValue), Is.GreaterThan(2));
            Assert.That(_full.Tel.NodeBuffs, Is.Not.Empty);
            Assert.That(_shop.Result.CommandExecutions.Select(c => c.Command.Kind), Does.Contain(OfficialSimCommandKind.ShopRemoveCard));
        }

        private Sample Run(string classId, long seed, IOfficialSimulationPolicy policy)
        {
            var s = new Sample { Request = new OfficialSimRequest { ClassId = classId, Seed = seed }, Policy = policy };
            s.Result = _sim.RunWithTelemetry(s.Request, policy, out s.Tel);
            Assert.That(s.Result.Outcome, Is.EqualTo(OfficialSimOutcome.Defeat).Or.EqualTo(OfficialSimOutcome.Victory), s.Result.ErrorDetail);
            return s;
        }

        private OfficialValidatedRunInput Input(Sample s, OfficialRunTelemetry tel, IEnumerable<OfficialCardOfferObservation> offers = null, IEnumerable<Tcr1BattleInput> tcr = null) =>
            new OfficialValidatedRunInput(s.Result, s.Request, s.Policy, _catalog, telemetry: tel, cardOffers: offers, tcr1BattleInputs: tcr);

        private static OfficialRunTelemetry With(OfficialRunTelemetry t,
            IEnumerable<OfficialBattleTelemetry> battles = null, IEnumerable<OfficialCardOfferObservation> offers = null,
            IEnumerable<OfficialCardAcquisition> acquisitions = null, IEnumerable<OfficialEventObservation> events = null,
            IEnumerable<OfficialNodeBuffObservation> buffs = null, int? sealOpportunities = null, int? sealTriggers = null,
            IEnumerable<string> relics = null, IEnumerable<OfficialCardRemoval> removals = null) =>
            new OfficialRunTelemetry(battles ?? t.Battles, t.RunStrategyContext, offers ?? t.CardOffers, acquisitions ?? t.CardAcquisitions,
                events ?? t.Events, buffs ?? t.NodeBuffs, sealOpportunities ?? t.ShopSealOpportunities, sealTriggers ?? t.ShopSealTriggers,
                relics ?? t.StartingRelicIds, removals ?? t.CardRemovals);

        private static OfficialBattleTelemetry CopyBattle(OfficialBattleTelemetry source, Action<OfficialBattleTelemetry> change)
        {
            var copy = (OfficialBattleTelemetry)typeof(object).GetMethod("MemberwiseClone", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(source, null);
            change(copy);
            return copy;
        }

        private static OfficialEventObservation CopyEvent(OfficialEventObservation e, string eventId = null, string nodeId = null, int? option = null, bool? death = null) =>
            new OfficialEventObservation(eventId ?? e.EventId, nodeId ?? e.NodeId) { SelectedOption = option ?? e.SelectedOption, CausedDeath = death ?? e.CausedDeath };

        /// <summary>한 소비 경계라도 통과시키면 실패한다: 공식 통계(TCR-1 포함)·CRN·시작 유물 평가.</summary>
        private void AssertBlockedEverywhere(string what, Sample s, OfficialValidatedRunInput bad)
        {
            var report = Engine.Evaluate(new OfficialStatisticsEvaluationRequest { RequestId = "exec06", Catalog = _catalog, Inputs = new[] { bad } });
            var clean = Input(s, s.Tel);
            var crn = Engine.CompareCrnInputs("FinalHp", "FullRun", "real", "bad", what, new[] { clean }, new[] { bad }, (i, v) => i.Result.FinalHp);
            var arm = StartingRelicArmEvidence.From(bad);
            Assert.Multiple(() =>
            {
                Assert.That(report.Population.Tcr1InvalidatedRuns, Is.EqualTo(1), what + ": 공식 통계");
                Assert.That(report.Population.ValidResults, Is.Zero, what + ": 공식 통계");
                Assert.That(report.Tcr1Summary.ValidRuns, Is.Zero, what + ": TCR-1");
                Assert.That(crn.ValidPairCount, Is.Zero, what + ": CRN");
                Assert.That(arm.IsTcr1Valid, Is.False, what + ": 시작 유물 평가");
                Assert.That(arm.StartingRelicIds, Is.Null, what + ": 시작 유물 평가");
            });
        }

        // ========== PM-R01 ==========

        [Test]
        public void R01_NormalRuns_AreAcceptedByEveryConsumer()
        {
            foreach (var s in new[] { _full, _shop })
            {
                var input = Input(s, s.Tel);
                var report = Engine.Evaluate(new OfficialStatisticsEvaluationRequest { RequestId = "exec06-ok", Catalog = _catalog, Inputs = new[] { input } });
                Assert.That(OfficialTcr1Engine.VerifyRunTelemetryIntegrity(s.Result, s.Tel, _catalog), Is.Empty);
                Assert.That(report.Population.ValidResults, Is.EqualTo(1));
                Assert.That(report.Population.Tcr1InvalidatedRuns, Is.Zero);
                Assert.That(report.Tcr1Summary.ValidRuns, Is.EqualTo(1));
                Assert.That(Engine.CompareCrnInputs("FinalHp", "FullRun", "A", "B", "same", new[] { input }, new[] { input }, (i, v) => i.Result.FinalHp).ValidPairCount, Is.EqualTo(1));
                Assert.That(StartingRelicArmEvidence.From(input).StartingRelicIds, Is.EqualTo(s.Tel.StartingRelicIds));
            }
        }

        [Test]
        public void R01_01_CardOffersThatWereNotOffered_AreBlocked()
        {
            var t = _full.Tel;
            var first = t.CardOffers[0];
            string other = _catalog.OfficialCardIds.First(id => t.CardOffers.Take(3).All(o => o.CardId != id));
            OfficialCardOfferObservation Offer(OfficialCardOfferObservation o, string card = null, bool? picked = null, bool? acquired = null, string context = null) =>
                new OfficialCardOfferObservation(card ?? o.CardId, o.WasEligible, picked ?? o.WasPicked, acquired ?? o.WasAcquired, context ?? o.SourceContext);
            var cases = new Dictionary<string, OfficialCardOfferObservation[]>
            {
                ["제시되지 않은 카드"] = new[] { Offer(first, card: other) }.Concat(t.CardOffers.Skip(1)).ToArray(),
                ["더해진 제시"] = t.CardOffers.Concat(new[] { new OfficialCardOfferObservation(other, true, false, false, "BattleReward") }).ToArray(),
                ["중복된 제시"] = t.CardOffers.Take(1).Concat(t.CardOffers).ToArray(),
                ["빠진 제시"] = t.CardOffers.Skip(1).ToArray(),
                ["모두 빠진 제시"] = Array.Empty<OfficialCardOfferObservation>(),
                ["뒤집힌 선택"] = new[] { Offer(first, picked: !first.WasPicked, acquired: !first.WasAcquired) }.Concat(t.CardOffers.Skip(1)).ToArray(),
                ["다른 출처"] = new[] { Offer(first, context: "Event") }.Concat(t.CardOffers.Skip(1)).ToArray()
            };
            foreach (var c in cases)
            {
                AssertBlockedEverywhere("별도 전달: " + c.Key, _full, Input(_full, t, offers: c.Value));
                AssertBlockedEverywhere("관측 안: " + c.Key, _full, Input(_full, With(t, offers: c.Value)));
                // 따로 전달한 목록이 옳아도 관측 자체가 틀리면 막는다.
                AssertBlockedEverywhere("관측만: " + c.Key, _full, Input(_full, With(t, offers: c.Value), offers: t.CardOffers));
            }
        }

        [Test]
        public void R01_01_AcquisitionsThatContradictTheExecution_AreBlocked()
        {
            var t = _full.Tel;
            var a = t.CardAcquisitions.First(x => x.Route == "BattleReward");
            var shop = t.CardAcquisitions.First(x => x.Route == "Shop");
            var rest = t.CardAcquisitions.Where(x => x != a).ToArray();
            OfficialCardAcquisition[] Swap(OfficialCardAcquisition from, OfficialCardAcquisition to) => t.CardAcquisitions.Select(x => x == from ? to : x).ToArray();
            // 카드 ID까지 바꾸는 반례는 최종 덱 산술로도 걸린다. 개체·노드·전투 순번만 바꾸면 산술은 그대로다.
            var sameRoute = t.CardAcquisitions.First(x => x.Route == "BattleReward" && x.NodeId != a.NodeId && x.CardId != a.CardId);
            var cases = new Dictionary<string, OfficialCardAcquisition[]>
            {
                ["다른 개체 번호"] = Swap(a, new OfficialCardAcquisition(a.InstanceId + 5000, a.CardId, a.Route, a.NodeId, a.BattlesBefore)),
                ["보상 획득을 다른 보상 노드로"] = Swap(a, new OfficialCardAcquisition(a.InstanceId, a.CardId, a.Route, sameRoute.NodeId, sameRoute.BattlesBefore)),
                ["전투 순번"] = Swap(a, new OfficialCardAcquisition(a.InstanceId, a.CardId, a.Route, a.NodeId, a.BattlesBefore + 1)),
                ["알 수 없는 경로"] = Swap(shop, new OfficialCardAcquisition(shop.InstanceId, shop.CardId, "Other:ShopLeave", shop.NodeId, shop.BattlesBefore)),
                ["같은 개체 두 번"] = rest.Concat(new[] { rest[0] }).ToArray()
            };
            foreach (var c in cases) AssertBlockedEverywhere(c.Key, _full, Input(_full, With(t, acquisitions: c.Value)));
        }

        [Test]
        public void R01_02_EventObservationsThatDidNotHappen_AreBlocked()
        {
            var t = _full.Tel;
            var e = t.Events.First(x => x.SelectedOption.HasValue);
            OfficialEventObservation[] Swap(OfficialEventObservation to) => t.Events.Select(x => x == e ? to : x).ToArray();
            string otherEvent = t.Events.First(x => x.EventId != e.EventId).EventId;
            var cases = new Dictionary<string, OfficialEventObservation[]>
            {
                ["방문한 전투 노드 F1-N1에 붙은 이벤트"] = t.Events.Concat(new[] { new OfficialEventObservation("EVT_DEVIL_PACT", "F1-N1") { SelectedOption = 1 } }).ToArray(),
                ["이벤트를 전투 노드로 옮김"] = Swap(CopyEvent(e, nodeId: "F1-N1")),
                ["다른 이벤트 ID"] = Swap(CopyEvent(e, eventId: otherEvent)),
                ["고르지 않은 선택지"] = Swap(CopyEvent(e, option: e.SelectedOption == 1 ? 2 : 1)),
                ["선택 기록 없음"] = Swap(new OfficialEventObservation(e.EventId, e.NodeId)),
                ["일어나지 않은 사망"] = Swap(CopyEvent(e, death: true)),
                ["중복"] = t.Events.Concat(new[] { e }).ToArray(),
                ["누락"] = t.Events.Where(x => x != e).ToArray(),
                ["모두 누락"] = Array.Empty<OfficialEventObservation>()
            };
            foreach (var c in cases) AssertBlockedEverywhere(c.Key, _full, Input(_full, With(t, events: c.Value)));
        }

        [Test]
        public void R01_03_StartingRelicsAndBattleRelicsChangedTogether_AreBlocked()
        {
            // 관측 목록 둘이 서로 같아도 실제 전투 시작 상태(InitialBattleSnapshot)와 다르면 근거가 아니다.
            foreach (var (what, relics) in new[] { ("G0로 위조", Array.Empty<string>()), ("G1로 위조", new[] { RelicIds.NormalBoneCharm }), ("다른 클래스", new[] { RelicIds.StarterToken }) })
            {
                foreach (var s in new[] { _full, RunFirstBattle() })
                {
                    var battles = s.Tel.Battles.Select(b => CopyBattle(b, x =>
                    {
                        x.RelicIdsAtStart = b.RelicIdsAtStart.Where(r => !s.Tel.StartingRelicIds.Contains(r)).Concat(relics).OrderBy(r => r, StringComparer.Ordinal).ToArray();
                        x.RelicTriggerCounts = b.RelicTriggerCounts.Where(k => x.RelicIdsAtStart.Contains(k.Key)).ToDictionary(k => k.Key, k => k.Value);
                        x.RelicOpportunityIds = b.RelicOpportunityIds.Where(x.RelicIdsAtStart.Contains).ToArray();
                    })).ToArray();
                    var tel = With(s.Tel, battles: battles, relics: relics);
                    // 최종 유물 목록까지 같은 값으로 맞춰도 실제 첫 전투의 상태는 남아 있다.
                    var issues = OfficialTcr1Engine.VerifyRunTelemetryIntegrity(s.Result, tel, _catalog);
                    Assert.That(issues, Has.Some.Contains("SNAPSHOT").Or.Some.Contains("INITIAL_STATE"), what);
                    AssertBlockedEverywhere(what, s, Input(s, tel));
                    AssertBlockedEverywhere(what + " (시작 유물만)", s, Input(s, With(s.Tel, relics: relics)));
                }
            }
        }

        private Sample RunFirstBattle()
        {
            var s = new Sample { Request = new OfficialSimRequest { ClassId = "NEC", Seed = 2027L, MaxFloor = 1, Scope = OfficialSimScope.SingleBattle }, Policy = OfficialStrategyPolicies.CreateTempo(_catalog) };
            s.Result = _sim.RunWithTelemetry(s.Request, s.Policy, out s.Tel);
            return s;
        }

        [Test]
        public void R01_03_LaterBattleRelicsAndTriggers_MustMatchTheBattleSnapshot()
        {
            var t = _full.Tel;
            int last = t.Battles.Count - 1;
            string gained = t.Battles[last].RelicIdsAtStart.First(r => !t.StartingRelicIds.Contains(r));
            OfficialRunTelemetry Change(int at, Action<OfficialBattleTelemetry> change) => With(t, battles: t.Battles.Select((b, i) => i == at ? CopyBattle(b, change) : b));
            AssertBlockedEverywhere("얻기 전 전투의 보유", _full, Input(_full, Change(0, b => b.RelicIdsAtStart = b.RelicIdsAtStart.Concat(new[] { gained }).ToArray())));
            AssertBlockedEverywhere("뒤 전투의 보유 누락", _full, Input(_full, Change(last, b => b.RelicIdsAtStart = b.RelicIdsAtStart.Where(r => r != gained).ToArray())));
            int unused = Enumerable.Range(0, t.Battles.Count).First(i => !t.Battles[i].RelicTriggerCounts.ContainsKey(RelicIds.StarterCrown));
            AssertBlockedEverywhere("일어나지 않은 발동", _full, Input(_full, Change(unused, b =>
            {
                b.RelicTriggerCounts = b.RelicTriggerCounts.Concat(new[] { new KeyValuePair<string, int>(RelicIds.StarterCrown, 1) }).ToDictionary(k => k.Key, k => k.Value);
                b.RelicOpportunityIds = b.RelicOpportunityIds.Concat(new[] { RelicIds.StarterCrown }).Distinct().ToArray();
            })));
        }

        [Test]
        public void R01_04_ShopRemoval_IsObservedAsShopAndVerifiedAgainstTheRemovedInstance()
        {
            var t = _shop.Tel;
            var removed = _shop.Result.CommandExecutions.Where(c => c.Command.Kind == OfficialSimCommandKind.ShopRemoveCard).Select(c => c.Command.RemoveCardInstanceId.Value).ToArray();
            Assert.That(t.CardRemovals.Where(r => r.Route == "Shop").Select(r => r.InstanceId), Is.EquivalentTo(removed), "상점 제거는 상점 경로로 관측한다");

            var r0 = t.CardRemovals.First(r => removed.Contains(r.InstanceId));
            int kept = t.CardAcquisitions.First(a => t.CardRemovals.All(r => r.InstanceId != a.InstanceId)).InstanceId;
            OfficialCardRemoval[] Swap(OfficialCardRemoval to) => t.CardRemovals.Select(r => r == r0 ? to : r).ToArray();
            var cases = new Dictionary<string, OfficialCardRemoval[]>
            {
                ["Other:ShopRemoveCard"] = Swap(new OfficialCardRemoval(r0.InstanceId, r0.CardId, "Other:ShopRemoveCard", r0.NodeId)),
                ["Other:ShopConfirmLethalRemove"] = Swap(new OfficialCardRemoval(r0.InstanceId, r0.CardId, "Other:ShopConfirmLethalRemove", r0.NodeId)),
                ["빈 경로"] = Swap(new OfficialCardRemoval(r0.InstanceId, r0.CardId, "", r0.NodeId)),
                ["명령이 없는 노드"] = Swap(new OfficialCardRemoval(r0.InstanceId, r0.CardId, "Shop", "F1-N1")),
                ["지우지 않은 개체"] = Swap(new OfficialCardRemoval(kept, r0.CardId, "Shop", r0.NodeId)),
                ["이벤트 제거로 바꿈"] = Swap(new OfficialCardRemoval(r0.InstanceId, r0.CardId, "Event", r0.NodeId)),
                ["누락"] = t.CardRemovals.Where(r => r != r0).ToArray(),
                ["중복"] = t.CardRemovals.Concat(new[] { r0 }).ToArray()
            };
            foreach (var c in cases) AssertBlockedEverywhere(c.Key, _shop, Input(_shop, With(t, removals: c.Value)));
        }

        [Test]
        public void R01_04_LethalShopRemoval_IsARemovalOnlyWhenConfirmed()
        {
            Assert.That(OfficialRunTelemetryCollector.RouteOf(OfficialSimCommandKind.ShopConfirmLethalRemove), Is.EqualTo("Shop"));
            Assert.That(OfficialRunTelemetryCollector.RouteOf(OfficialSimCommandKind.ShopRemoveCard), Is.EqualTo("Shop"));

            // 같은 제거를 치명 확인 두 단계로 실행한 기록으로 바꾼다. 확인하면 상점 제거로 인정하고, 확인 없이 취소만 하면 저장과 모순이다.
            var run = Run("BEA", 2026L, new ShopRemovalPolicy(OfficialStrategyPolicies.CreateSurvive(_catalog)));
            int at = run.Result.CommandExecutions.FindIndex(c => c.Command.Kind == OfficialSimCommandKind.ShopRemoveCard);
            var original = run.Result.CommandExecutions[at];
            int id = original.Command.RemoveCardInstanceId.Value;
            run.Result.CommandExecutions.Insert(at + 1, OfficialCommandExecutionRecord.StartedRunCommand(original.CommandIndex,
                new OfficialSimCommand(OfficialSimCommandKind.ShopConfirmLethalRemove, "shop:confirm_lethal_remove", removeCardInstanceId: id), original.NodeId));
            Assert.That(OfficialTcr1Engine.VerifyRunTelemetryIntegrity(run.Result, run.Tel, _catalog), Is.Empty);

            run.Result.CommandExecutions[at + 1] = OfficialCommandExecutionRecord.StartedRunCommand(original.CommandIndex,
                new OfficialSimCommand(OfficialSimCommandKind.ShopCancelLethalRemove, "shop:cancel_lethal_remove"), original.NodeId);
            Assert.That(OfficialTcr1Engine.VerifyRunTelemetryIntegrity(run.Result, run.Tel, _catalog), Is.Not.Empty, "취소한 제거는 제거가 아니다");
        }

        [Test]
        public void R01_05_EmptyTcr1InputsAndSharedReferences_DoNotSkipVerification()
        {
            var t = _full.Tel;
            var badEvents = With(t, events: Array.Empty<OfficialEventObservation>());
            AssertBlockedEverywhere("TCR-1 입력을 비워 검증을 건너뜀", _full, Input(_full, badEvents, tcr: Array.Empty<Tcr1BattleInput>()));
            AssertBlockedEverywhere("전투 관측을 통째로 뺌", _full, Input(_full, With(t, battles: Array.Empty<OfficialBattleTelemetry>())));
            var inputs = t.Battles.Select(b => b.Tcr1Input).ToArray();
            AssertBlockedEverywhere("일부 전투의 TCR-1 입력만 전달", _full, Input(_full, t, tcr: inputs.Take(inputs.Length - 1)));
            // 같은 객체를 두 곳에 넘겨 서로 같다는 것만으로는 통과하지 않는다.
            var forged = t.CardOffers.Skip(3).ToArray();
            AssertBlockedEverywhere("같은 참조", _full, Input(_full, With(t, offers: forged), offers: forged));
        }

        [Test]
        public void R01_05_NodeBuffAndShopSealObservations_MustMatchTheExecution()
        {
            var t = _full.Tel;
            var b = t.NodeBuffs[0];
            OfficialNodeBuffObservation Buff(string id, int node, bool resolved, int applied) =>
                new OfficialNodeBuffObservation(id, b.AcquisitionOrder, b.AcquiredFloor, node, b.DurationNodes) { Resolved = resolved, BattlesApplied = applied };
            string other = b.DefinitionId == "NB.ALLY_ATK" ? "NB.PLAYER_SHIELD" : "NB.ALLY_ATK";
            foreach (var (what, changed) in new[]
            {
                ("다른 버프", Buff(other, b.AcquiredNode, b.Resolved, b.BattlesApplied)), ("다른 노드", Buff(b.DefinitionId, 1, b.Resolved, b.BattlesApplied)),
                ("만료", Buff(b.DefinitionId, b.AcquiredNode, !b.Resolved, b.BattlesApplied)), ("적용 전투 수", Buff(b.DefinitionId, b.AcquiredNode, b.Resolved, b.BattlesApplied + 1))
            })
                AssertBlockedEverywhere(what, _full, Input(_full, With(t, buffs: new[] { changed }.Concat(t.NodeBuffs.Skip(1)))));
            AssertBlockedEverywhere("상점 인장 기회", _full, Input(_full, With(t, sealOpportunities: t.ShopSealOpportunities + 1)));
            AssertBlockedEverywhere("상점 인장 발동", _full, Input(_full, With(t, sealTriggers: t.ShopSealTriggers + 1)));
        }

        [Test]
        public void R01_06_StandaloneBattle_KeepsItsContractAndRejectsRunObservations()
        {
            var req = new OfficialBattleSimRequest { ClassId = "HOL", EncounterId = "ENC.F1.N1", RunSeed = 7L, BattleSeed = 7 };
            var policy = OfficialStrategyPolicies.CreateTempo(_catalog);
            var res = _sim.RunBattleWithTelemetry(req, policy, out var tel);
            Assert.That(OfficialTcr1Engine.VerifyRunTelemetryIntegrity(res, tel, _catalog), Is.Empty);
            Assert.That(OfficialTcr1Engine.VerifyRunTelemetryIntegrity(res, With(tel, events: new[] { new OfficialEventObservation("EVT_DEVIL_PACT", "F1-N1") }), _catalog), Is.Not.Empty);
            Assert.That(OfficialTcr1Engine.VerifyRunTelemetryIntegrity(res, With(tel, offers: new[] { new OfficialCardOfferObservation(Check, true, false, false, "BattleReward") }), _catalog), Is.Not.Empty);
        }

        // ========== PM-R02 ==========

        /// <summary>공식 유물을 가진 실제 Core 전투 하나와 거기에 붙은 수집기.</summary>
        private sealed class Arena
        {
            private readonly OfficialProductCatalog _catalog;
            public readonly BattleContext Battle;
            private readonly OfficialBattleMeasurementCollector _collector;
            private int _id = 500;

            public Arena(OfficialProductCatalog catalog, string relic, int drawPile = 0, int hand = 0)
            {
                _catalog = catalog;
                Battle = new BattleContext(93) { DataVersion = "RD18-V1.0", Cards = catalog.Cards, EnemyKits = new EnemyKitCatalog() };
                Battle.Player = new RuntimePlayer("P", 80, new RuntimeDeck(Array.Empty<RuntimeCard>(), Battle.Random));
                Battle.EventSink = new RecordingBattleEventSink();
                Battle.Relics.Add(relic);
                OfficialRelicEffects.Attach(Battle);
                _collector = new OfficialBattleMeasurementCollector(catalog, 0, 1, "TEST", Array.Empty<string>(), new[] { relic }, Battle);
                Battle.MeasurementObserver = _collector;
                Battle.StartPlayerTurn(); // 빈 덱으로 연다. 턴 시작 드로우가 아래 배치를 바꾸지 않는다.
                for (int i = 0; i < drawPile; i++) Battle.Player.Deck.InsertAtRandomInDrawPile(Card(Filler, 1 + i));
                for (int i = 0; i < hand; i++) Assert.That(Battle.Player.Deck.AddToHand(Card(Filler, 100 + i)), Is.True);
            }

            private RuntimeCard Card(string id, int instance)
            {
                var card = _catalog.Cards.Get(id).CreateCard(instance);
                card.IsFromRunDeck = true;
                return card;
            }

            public RuntimeMonster Ally(int hp = 20, SlotPosition slot = SlotPosition.Front)
            {
                var m = new RuntimeMonster("A" + ++_id, Filler, hp, 2, 0, null, false);
                Assert.That(Battle.Field.TrySummonAlly(m, slot, Battle), Is.EqualTo(SummonResult.Placed));
                Battle.Queue.Process();
                return m;
            }

            public RuntimeEnemy Enemy(int hp = 60, int atk = 3)
            {
                var e = new RuntimeEnemy("E" + ++_id, "K1", hp, atk, 0, false);
                Assert.That(Battle.Field.PlaceEnemy(e, Battle.Enemies.Any() ? SlotPosition.Middle : SlotPosition.Front, Battle), Is.True);
                return e;
            }

            public void Judge(Action<BattleContext> body) => Battle.ExecuteJudgment(new JudgmentInputRecord("Test"), c => { body(c); c.Queue.Process(); });

            public void Shield(RuntimeUnit unit, int amount) => Judge(c => c.RunWithOrigin(new StatusOrigin { Source = BattleEventSource.System },
                new BattleMeasurementSource(BattleMeasurementSourceKind.NodeBuff, "NB.PLAYER_SHIELD"), () => unit.Statuses.Apply(StatusType.Shield, amount, c)));

            public void Hit(RuntimeUnit source, RuntimeUnit target, int damage) => Judge(c => c.Queue.EnqueueMain(new DamageAction
            {
                Source = source, Target = target, BaseDamage = damage,
                EventSource = source is RuntimeEnemy ? BattleEventSource.EnemyAction : BattleEventSource.DirectAttack, IsDirectAttack = source is RuntimeMonster
            }));

            public void Heal(RuntimeMonster unit, int amount) => Judge(c =>
            {
                c.CurrentMeasurementSource = new BattleMeasurementSource(BattleMeasurementSourceKind.SkillCard, "RD15_C_HOL_SK01");
                c.Heal(unit, amount, "Test");
            });

            /// <summary>한 번 직접 써서 뽑을 수 없게 된 카드를 버린 더미에 둔다 (RD07-TP06). Core의 드로우는 이 카드를 되섞지 않는다.</summary>
            public void DiscardUsedTopCard()
            {
                var card = Card(Filler, ++_id);
                Assert.That(Battle.Player.Deck.AddToHand(card), Is.True);
                Battle.Player.Deck.DiscardFromHand(card);
                card.TopDirectUsedInBattle = true;
            }

            public void Play(string id, RuntimeUnit target = null)
            {
                var card = Card(id, ++_id);
                Assert.That(Battle.Player.Deck.AddToHand(card), Is.True, id);
                Battle.Player.CurrentCrystal += card.Cost;
                Assert.That(Battle.PlayCard(card, target), Is.EqualTo(PlayResult.Ok), id);
            }

            public OfficialBattleTelemetry Finish(int expectedOpportunity, int expectedTriggers, string relic, string why)
            {
                var t = _collector.FinalizeBattle(Battle, new OfficialSimBattleRecord { EncounterId = "TEST", Kind = NodeKind.Battle, CoreOutcome = BattleOutcome.Victory }, "NEC", 1L);
                Assert.That(t.RelicTriggerCounts.TryGetValue(relic, out int n) ? n : 0, Is.EqualTo(expectedTriggers), why + " (Core 발동)");
                Assert.That(t.RelicOpportunityIds.Contains(relic) ? 1 : 0, Is.EqualTo(expectedOpportunity), why + " (발동 기회)");
                return t;
            }
        }

        [Test]
        public void R02_01_Scripture_OpportunityFollowsTheTargetCoreSelected()
        {
            const string S04 = RelicIds.StarterScripture;
            // PM 반례: 모두 만피면 Core는 회복된 A를 고른다. A의 Shield가 99라 효과는 0이다. 고르지 않은 B의 여유는 기회가 아니다.
            var a = new Arena(_catalog, S04);
            RuntimeMonster healed = a.Ally(), other = a.Ally(slot: SlotPosition.Middle);
            a.Hit(a.Enemy(), healed, 1);
            a.Shield(healed, StatusContainer.MaxShield);
            a.Heal(healed, 5);
            Assert.That((healed.CurrentHP, healed.Shield, other.CurrentHP, other.Shield), Is.EqualTo((20, 99, 20, 0)), "전제");
            a.Finish(0, 0, S04, "A 만피·Shield 99, B 만피·Shield 0");

            // 같은 배치에서 A의 Shield가 98이면 A에게 1이 들어간다.
            var room = new Arena(_catalog, S04);
            healed = room.Ally(); other = room.Ally(slot: SlotPosition.Middle);
            room.Hit(room.Enemy(), healed, 1);
            room.Shield(healed, 98);
            room.Heal(healed, 5);
            Assert.That((healed.Shield, other.Shield), Is.EqualTo((99, 0)));
            room.Finish(1, 1, S04, "A Shield 98");

            // B가 다쳤으면 Core는 결손이 큰 B를 고른다. A의 상한은 상관없다.
            var hurt = new Arena(_catalog, S04);
            healed = hurt.Ally(); other = hurt.Ally(slot: SlotPosition.Middle);
            var foe = hurt.Enemy();
            hurt.Hit(foe, healed, 1);
            hurt.Hit(foe, other, 6);
            hurt.Shield(healed, StatusContainer.MaxShield);
            hurt.Heal(healed, 5);
            Assert.That(other.CurrentHP, Is.EqualTo(18));
            hurt.Finish(1, 1, S04, "B 결손");

            // 회복할 수 없는 A는 대상에서 빠진다. 만피 B는 원래 회복 대상이 아니므로 대상이 없다.
            var blocked = new Arena(_catalog, S04);
            healed = blocked.Ally(); blocked.Ally(slot: SlotPosition.Middle);
            blocked.Hit(blocked.Enemy(), healed, 1);
            blocked.Judge(c =>
            {
                c.CurrentMeasurementSource = new BattleMeasurementSource(BattleMeasurementSourceKind.SkillCard, "RD15_C_HOL_SK01");
                c.Heal(healed, 5, "Test");
                healed.Flags.CannotHeal = true;
            });
            blocked.Finish(0, 0, S04, "적격 대상 없음");
        }

        [Test]
        public void R02_02_OldMap_OpportunityIsJudgedAfterTheCardsOwnEffects()
        {
            const string N03 = RelicIds.NormalOldMap;
            // PM 반례: 쓰는 순간에는 손패가 10장 미만이라 뽑을 수 있어 보이지만, 카드가 스스로 뽑아 10장이 되면 지도는 뽑지 않는다.
            var full = new Arena(_catalog, N03, drawPile: 3, hand: 8);
            full.Enemy();
            full.Play(Redeploy);
            Assert.That(full.Battle.Player.Deck.Hand.Count, Is.EqualTo(RuntimeDeck.HandLimit), "전제");
            full.Finish(0, 0, N03, "고유 드로우 뒤 손패 10장");

            // 카드가 마지막 카드까지 뽑아 가면 지도가 뽑을 카드가 없다.
            var empty = new Arena(_catalog, N03, drawPile: 2);
            empty.Enemy();
            empty.Play(Redeploy);
            Assert.That(empty.Battle.Player.Deck.DrawPile, Is.Empty, "전제");
            empty.Finish(0, 0, N03, "고유 드로우 뒤 빈 더미");

            var ok = new Arena(_catalog, N03, drawPile: 3, hand: 7);
            ok.Enemy();
            ok.Play(Redeploy);
            Assert.That(ok.Battle.Player.Deck.Hand.Count, Is.EqualTo(10));
            ok.Finish(1, 1, N03, "고유 드로우 뒤 손패 9장");

            // 첫 카드에서 못 썼으면 다음 카드에서 다시 본다. 발동은 전투당 1회다.
            var later = new Arena(_catalog, N03, drawPile: 6);
            later.Enemy();
            for (int i = 0; i < 3; i++) later.Play(Check, later.Battle.Enemies[0]);
            later.Finish(1, 1, N03, "전투당 1회");
        }

        [Test]
        public void R02_03_DrawRelics_DoNotCountCardsCoreCannotDraw()
        {
            // 직접 쓴 TOP 카드는 버린 더미에 있어도 다시 뽑을 수 없다. 그 카드만 남았으면 드로우 유물 셋 모두 기회가 없다.
            foreach (bool drawable in new[] { false, true })
            {
                int expected = drawable ? 1 : 0;
                string why = drawable ? "뽑을 카드 1장" : "직접 쓴 TOP 카드만 남음";

                var map = new Arena(_catalog, RelicIds.NormalOldMap, drawPile: expected);
                map.DiscardUsedTopCard();
                map.Play(Check, map.Enemy());
                map.Finish(expected, expected, RelicIds.NormalOldMap, "N03 " + why);

                var ash = new Arena(_catalog, RelicIds.NormalAshPouch, drawPile: expected);
                ash.DiscardUsedTopCard();
                ash.Hit(ash.Enemy(), ash.Ally(2), 5);
                ash.Finish(expected, expected, RelicIds.NormalAshPouch, "N07 " + why);

                var token = new Arena(_catalog, RelicIds.StarterToken, drawPile: expected);
                token.DiscardUsedTopCard();
                var ally = token.Ally();
                var prey = token.Enemy(10);
                token.Enemy();
                token.Hit(ally, prey, 9);
                token.Finish(expected, expected, RelicIds.StarterToken, "S03 " + why);
            }
        }

        [Test]
        public void R02_03_SealPouch_NeedsABattleMadeCurseEnteringTheDiscardPile()
        {
            const string B03 = RelicIds.BossSealPouch;
            var drawn = new Arena(_catalog, B03);
            var boss = drawn.Enemy();
            drawn.Judge(c => c.AddBossCurse(boss, "TEST", 1, "CUR_001"));
            Assert.That(drawn.Battle.Player.Deck.DrawPile.Count, Is.EqualTo(1), "전제: 뽑을 더미에 생겼다");
            drawn.Finish(0, 0, B03, "버린 더미에 들어가지 않은 허무");

            var discarded = new Arena(_catalog, B03);
            boss = discarded.Enemy();
            discarded.Judge(c => c.AddBossCurse(boss, "TEST", 1, "CUR_001"));
            var deck = discarded.Battle.Player.Deck;
            discarded.Judge(c => deck.DiscardFromHand(deck.Draw(1).Single()));
            discarded.Finish(1, 1, B03, "버린 더미에 들어간 허무");

            // 런 덱의 저주는 대상이 아니다.
            var owned = new Arena(_catalog, B03);
            var curse = _catalog.Cards.Get("CUR_001").CreateCard(700);
            curse.IsFromRunDeck = true;
            owned.Battle.Player.Deck.AddToHand(curse);
            owned.Judge(c => owned.Battle.Player.Deck.DiscardFromHand(curse));
            owned.Finish(0, 0, B03, "런 덱의 허무");
        }

        [Test]
        public void R02_04_ShieldCapRelics_KeepExec05Boundaries()
        {
            foreach (var (shield, expected) in new[] { (0, 1), (98, 1), (99, 0) })
            {
                // B04: 적 광역 직전 플레이어 Shield. N01: 전투 시작 Shield는 상한에 닿을 수 없어 언제나 1이다.
                var crown = new Arena(_catalog, RelicIds.BossCrownShard);
                var foe = crown.Enemy();
                if (shield > 0) crown.Shield(crown.Battle.Player, shield);
                crown.Judge(c => c.Queue.EnqueueMain(new DamageAction { Source = foe, Target = c.Player, BaseDamage = 3, IsArea = true, EventSource = BattleEventSource.EnemyAction }));
                crown.Finish(expected, expected, RelicIds.BossCrownShard, "B04 Shield " + shield);
            }
            foreach (var (shield, expected) in new[] { (0, 1), (94, 1), (95, 0) })
            {
                var iron = new Arena(_catalog, RelicIds.NormalIronShard);
                iron.Enemy();
                var ally = iron.Ally();
                if (shield > 0) iron.Shield(ally, shield);
                iron.Play(Cover, ally);
                iron.Finish(expected, expected, RelicIds.NormalIronShard, "N05 Shield " + shield + "+4");
            }
        }

        [Test]
        public void R02_05_OpportunityAndTrigger_StayDistinct()
        {
            // S01은 아군이 죽어 할인을 예약하면 기회이고, 유료 몬스터를 소환해야 발동이다. 둘을 같은 수로 만들지 않는다.
            const string S01 = RelicIds.StarterCrown;
            var reserved = new Arena(_catalog, S01);
            reserved.Hit(reserved.Enemy(), reserved.Ally(2), 5);
            reserved.Finish(1, 0, S01, "예약만 하고 소환하지 않음");

            var used = new Arena(_catalog, S01);
            used.Hit(used.Enemy(), used.Ally(2), 5);
            used.Play(Filler);
            used.Finish(1, 1, S01, "예약 뒤 유료 소환");

            var none = new Arena(_catalog, S01);
            none.Enemy();
            none.Play(Filler);
            none.Finish(0, 0, S01, "죽거나 희생한 아군 없음");
        }

        [Test]
        public void R02_05_RealRuns_ReportOpportunitiesOnlyForOwnedRelicsAndNeverBelowTriggers()
        {
            foreach (var s in new[] { _full, _shop })
                foreach (var b in s.Tel.Battles)
                {
                    Assert.That(b.RelicOpportunityIds, Is.SubsetOf(b.RelicIdsAtStart), b.EncounterId);
                    Assert.That(b.RelicTriggerCounts.Keys, Is.SubsetOf(b.RelicOpportunityIds), b.EncounterId);
                }
            var input = Input(_full, _full.Tel);
            var stats = Engine.Evaluate(new OfficialStatisticsEvaluationRequest { RequestId = "exec06-relics", Catalog = _catalog, Inputs = new[] { input } }).ByRelic;
            foreach (var r in stats.Where(r => r.RelicId != RelicIds.NormalShopSeal))
            {
                Assert.That(r.OpportunityBattles, Is.EqualTo(_full.Tel.Battles.Count(b => b.RelicOpportunityIds.Contains(r.RelicId))), r.RelicId);
                Assert.That(r.OpportunityBattles + r.UntriggerableBattles, Is.EqualTo(_full.Tel.Battles.Count(b => b.RelicIdsAtStart.Contains(r.RelicId))), r.RelicId);
            }
        }

        // ---------- 정상 런의 드문 경로 (무작위 선택으로 찾은 것) ----------

        /// <summary>전투는 실제 전략이 하고, 노드 선택은 고정 시드로 고르게 뽑아 드문 이벤트 경로를 지나게 한다.</summary>
        private sealed class VariedNodeChoices : IOfficialSimulationPolicy
        {
            private readonly IOfficialSimulationPolicy _battle;
            private readonly Random _pick;
            public VariedNodeChoices(IOfficialSimulationPolicy battle, int seed) { _battle = battle; _pick = new Random(seed); }
            public string PolicyId => _battle.PolicyId;
            public string PolicyVersion => _battle.PolicyVersion;
            public void BeginRun(OfficialSimRunContext context) => _battle.BeginRun(context);
            public void BeginBattle(OfficialSimBattleContext context) => _battle.BeginBattle(context);

            public OfficialSimCommand SelectCommand(OfficialSimState state, IReadOnlyList<OfficialSimCommand> legal)
            {
                string first = legal[0].Kind.ToString();
                if (!(first.StartsWith("Event") || first.StartsWith("Shop") || first.StartsWith("Rest") || first.Contains("Reward")))
                    return _battle.SelectCommand(state, legal);
                var groups = legal.Where(c => c.Kind != OfficialSimCommandKind.Forfeit)
                    .GroupBy(c => c.Kind + "#" + (c.Kind == OfficialSimCommandKind.EventSelectOption ? c.ChoiceIndex : 0)).ToArray();
                var group = groups[_pick.Next(groups.Length)].ToArray();
                return group[_pick.Next(group.Length)];
            }
        }

        /// <summary>
        /// 턴을 넘기기 전에 남은 공격을 모두 내보내는 시험용 전투. 공식 생존 정책은 죽을 아군을 내보내지 않으므로(IMP-062 FIX-01)
        /// 아래 두 드문 경로가 그 정책으로는 나오지 않는다. 정책이 아니라 통계 검사를 시험하는 표본이라 같은 시드의 같은 경로를 이렇게 지나간다.
        /// </summary>
        private sealed class SpendsEveryAttack : IOfficialSimulationPolicy
        {
            private readonly IOfficialSimulationPolicy _inner;
            public SpendsEveryAttack(IOfficialSimulationPolicy inner) => _inner = inner;
            public string PolicyId => _inner.PolicyId;
            public string PolicyVersion => _inner.PolicyVersion;
            public void BeginRun(OfficialSimRunContext context) => _inner.BeginRun(context);
            public void BeginBattle(OfficialSimBattleContext context) => _inner.BeginBattle(context);

            public OfficialSimCommand SelectCommand(OfficialSimState state, IReadOnlyList<OfficialSimCommand> legal)
            {
                var chosen = _inner.SelectCommand(state, legal);
                return chosen.Kind == OfficialSimCommandKind.EndTurn ? legal.FirstOrDefault(c => c.Kind == OfficialSimCommandKind.AutoAttackStep) ?? chosen : chosen;
            }
        }

        private Sample VariedSpendingEveryAttack(string classId, long seed, int pick) =>
            Run(classId, seed, new VariedNodeChoices(new SpendsEveryAttack(OfficialStrategyPolicies.CreateSurvive(_catalog)), pick));

        private Sample Varied(string classId, long seed, int pick)
        {
            return Run(classId, seed, new VariedNodeChoices(OfficialStrategyPolicies.CreateSurvive(_catalog), pick));
        }

        [Test]
        public void R01_06_CurseTakenBySkippingTheEventCard_IsAnEventAcquisition()
        {
            var s = Varied("NEC", 3023L, 92);
            var skip = s.Result.CommandExecutions.Single(c => c.Command.Kind == OfficialSimCommandKind.EventSkipCard
                && s.Tel.CardAcquisitions.Any(a => a.CardId == "CUR_005" && a.NodeId == c.NodeId));
            Assert.That(s.Tel.CardAcquisitions.Single(a => a.CardId == "CUR_005" && a.NodeId == skip.NodeId).Route, Is.EqualTo("Event"));
            Assert.That(OfficialTcr1Engine.VerifyRunTelemetryIntegrity(s.Result, s.Tel, _catalog), Is.Empty);
        }

        [Test]
        public void R01_06_CancelledLethalEvent_IsNotASelectedOption()
        {
            var s = VariedSpendingEveryAttack("BEA", 3247L, 190);
            var cancel = s.Result.CommandExecutions.Single(c => c.Command.Kind == OfficialSimCommandKind.EventCancelLethal);
            var requested = s.Result.CommandExecutions.Last(c => c.BattleIndex < 0 && c.NodeId == cancel.NodeId && c.CommandIndex < cancel.CommandIndex);
            Assert.That(requested.Command.ChoiceIndex, Is.EqualTo(1), "전제: 1번을 골라 치명 확인까지 갔다가 취소했다");
            Assert.That(s.Tel.Events.Single(e => e.NodeId == cancel.NodeId).SelectedOption, Is.Not.EqualTo(1));
            Assert.That(OfficialTcr1Engine.VerifyRunTelemetryIntegrity(s.Result, s.Tel, _catalog), Is.Empty);
        }

        [Test]
        public void R01_06_CurseDamageInTheOpeningHand_DoesNotExcludeANormalRun()
        {
            var s = Varied("NEC", 3003L, 12);
            var hurt = s.Result.Battles.First(b => b.EventLog.Batches[0] is var first
                && b.EventLog.Events.Skip(first.EventStartIndex).Take(first.EventCount).Any(e => e.DetailCode == "EFF.CUR_004"));
            Assert.That(HpIn(hurt.InitialBattleSnapshot), Is.EqualTo(hurt.HpStart - 3), "전제: 첫 손패의 피의 대가가 HP 3을 깎았다");
            Assert.That(Engine.ValidateInput(Input(s, s.Tel)).RejectionReasons, Is.Empty);

            foreach (int wrong in new[] { -3, -1, 1, 3 })
            {
                hurt.HpStart += wrong;
                Assert.That(Engine.ValidateInput(Input(s, s.Tel)).RejectionReasons, Has.Some.Contains("HpStartMismatchInitialSnapshot"), "틀린 시작 HP " + wrong);
                hurt.HpStart -= wrong;
            }
        }

        [Test]
        public void R01_06_DeathWhileTheNextTurnOpens_DoesNotExcludeANormalRun()
        {
            var s = VariedSpendingEveryAttack("ELE", 3148L, 193);
            var last = s.Result.Battles.Last();
            Assert.That(last.CoreOutcome, Is.EqualTo(BattleOutcome.Defeat));
            Assert.That(last.EventLog.Batches.Last().InputActionKind, Is.EqualTo("PlayerTurnStart"), "전제: 새 턴을 여는 중에 졌다");
            Assert.That(Engine.ValidateInput(Input(s, s.Tel)).RejectionReasons, Is.Empty);

            foreach (int wrong in new[] { -1, 1 })
            {
                last.Turns += wrong;
                Assert.That(Engine.ValidateInput(Input(s, s.Tel)).RejectionReasons, Has.Some.Contains("TurnsMismatchEndTurnHistory"), "틀린 턴 " + wrong);
                last.Turns -= wrong;
            }
        }

        private static int HpIn(OfficialBattleStateSnapshot snapshot) =>
            int.Parse(System.Text.RegularExpressions.Regex.Match(snapshot.Sections.Single(x => x.Key == "PlayerUnit").Value, @";HP=(-?\d+);").Groups[1].Value);
    }
}
