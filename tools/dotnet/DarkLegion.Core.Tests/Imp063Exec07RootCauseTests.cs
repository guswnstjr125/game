using System;
using System.Collections.Generic;
using System.Linq;
using DarkLegion.Core;
using DarkLegion.Sim;
using NUnit.Framework;
using static DarkLegion.Core.Tests.Imp061aRecordForge;
using Engine = DarkLegion.Sim.OfficialStatisticsEngine;

namespace DarkLegion.Core.Tests
{
    /// <summary>
    /// IMP-063 EXEC-07 R-DEF-01(카드 획득·제거 생명주기)·R-DEF-02(B04 왕관 파편 Core 규칙)의 반례와 정상 대조군.
    /// 생명주기는 실제 공식 런으로, B04는 Core가 실제로 피해를 처리하는 전투로 본다.
    /// </summary>
    [TestFixture]
    [Category("IMP_063")]
    [Category("IMP_063_EXEC07")]
    public sealed class Imp063Exec07RootCauseTests
    {
        private const string Crown = RelicIds.BossCrownShard, Shrapnel = "RD15_C_G03", Net = "RD15_C_BEA_TR03", Filler = "RD15_C_NEC_SM01";

        private OfficialProductCatalog _catalog;
        private readonly Dictionary<(string, long), Sample> _runs = new Dictionary<(string, long), Sample>();

        [OneTimeSetUp]
        public void OneTimeSetUp() => _catalog = DesignDataFiles.LoadOfficial();

        // ========== R-DEF-01 카드 생명주기 ==========

        private sealed class Sample
        {
            public OfficialSimRequest Request;
            public IOfficialSimulationPolicy Policy;
            public OfficialSimResult Result;
            public OfficialRunTelemetry Tel;
        }

        /// <summary>전투는 공식 정책대로 하고, 이벤트는 1번을 고르되 제거 이벤트에서는 상자의 저주를 먼저 지운다.</summary>
        private sealed class OpenChestThenRemove : IOfficialSimulationPolicy
        {
            private readonly IOfficialSimulationPolicy _inner;
            public OpenChestThenRemove(IOfficialSimulationPolicy inner) => _inner = inner;
            public string PolicyId => _inner.PolicyId;
            public string PolicyVersion => _inner.PolicyVersion;
            public void BeginRun(OfficialSimRunContext context) => _inner.BeginRun(context);
            public void BeginBattle(OfficialSimBattleContext context) => _inner.BeginBattle(context);
            public OfficialSimCommand SelectCommand(OfficialSimState state, IReadOnlyList<OfficialSimCommand> legal)
            {
                var options = legal.Where(c => c.Kind == OfficialSimCommandKind.EventSelectOption).ToArray();
                if (options.Length == 0) return _inner.SelectCommand(state, legal);
                var removals = options.Where(c => c.RemoveCardInstanceId.HasValue).ToArray();
                if (removals.Length > 0) return removals.FirstOrDefault(c => c.CardId == "CUR_003") ?? removals.OrderByDescending(c => c.RemoveCardInstanceId).First();
                return options.FirstOrDefault(c => c.ChoiceIndex == 1) ?? options[0];
            }
        }

        private Sample ChestRun(string classId, long seed)
        {
            if (_runs.TryGetValue((classId, seed), out var known)) return known;
            var s = new Sample { Request = new OfficialSimRequest { ClassId = classId, Seed = seed }, Policy = new OpenChestThenRemove(OfficialStrategyPolicies.CreateTempo(_catalog)) };
            s.Result = new OfficialCoreSimulator(_catalog).RunWithTelemetry(s.Request, s.Policy, out s.Tel);
            return _runs[(classId, seed)] = s;
        }

        private OfficialValidatedRunInput Input(Sample s, OfficialRunTelemetry tel = null, OfficialSimResult result = null) =>
            new OfficialValidatedRunInput(result ?? s.Result, s.Request, s.Policy, _catalog, telemetry: tel ?? s.Tel);

        private IReadOnlyList<string> Issues(Sample s, OfficialRunTelemetry tel = null, OfficialSimResult result = null) =>
            OfficialTcr1Engine.VerifyRunTelemetryIntegrity(result ?? s.Result, tel ?? s.Tel, _catalog);

        private void AssertEveryConsumer(string what, OfficialValidatedRunInput input, bool accepted)
        {
            var report = Engine.Evaluate(new OfficialStatisticsEvaluationRequest { RequestId = "exec07", Catalog = _catalog, Inputs = new[] { input } });
            var crn = Engine.CompareCrnInputs("FinalHp", "FullRun", "A", "B", what, new[] { input }, new[] { input }, (i, v) => i.Result.FinalHp);
            var arm = StartingRelicArmEvidence.From(input);
            int n = accepted ? 1 : 0;
            Assert.Multiple(() =>
            {
                Assert.That(report.Population.ValidResults, Is.EqualTo(n), what + ": 공식 통계");
                Assert.That(report.Tcr1Summary.ValidRuns, Is.EqualTo(n), what + ": TCR-1");
                Assert.That(crn.ValidPairCount, Is.EqualTo(n), what + ": CRN");
                Assert.That(arm.IsTcr1Valid, Is.EqualTo(accepted), what + ": 시작 유물 평가");
                if (accepted) Assert.That(report.Population.Tcr1InvalidatedRuns, Is.Zero, what + ": 무효 런");
            });
        }

        private static OfficialRunTelemetry Observe(OfficialRunTelemetry t, IEnumerable<OfficialCardAcquisition> acquisitions = null, IEnumerable<OfficialCardRemoval> removals = null) =>
            new OfficialRunTelemetry(t.Battles, t.RunStrategyContext, t.CardOffers, acquisitions ?? t.CardAcquisitions, t.Events, t.NodeBuffs,
                t.ShopSealOpportunities, t.ShopSealTriggers, t.StartingRelicIds, removals ?? t.CardRemovals);

        private static OfficialCardAcquisition Curse(Sample s) => s.Tel.CardAcquisitions.Single(a => a.CardId == "CUR_003");

        [TestCase("NEC", 346L)]
        [TestCase("NEC", 371L)]
        [TestCase("NEC", 478L)]
        [TestCase("ELE", 1008L)]
        [TestCase("BEA", 1008L)]
        [TestCase("HOL", 1008L)]
        public void D01_CurseRemovedBeforeTheNextBattle_IsStillAnAcquisition(string classId, long seed)
        {
            var s = ChestRun(classId, seed);
            var curse = Curse(s);
            var removal = s.Tel.CardRemovals.Single(r => r.InstanceId == curse.InstanceId);
            Assert.That((curse.NodeId, curse.Route, removal.NodeId, removal.Route), Is.EqualTo(("F1-N3", "Event", "F1-N4", "Event")), "전제: 상자에서 얻고 다음 노드에서 제거");
            Assert.That(s.Result.Battles.Any(b => b.Floor == 1 && b.Node > 2 && b.Node < 5), Is.False, "전제: 그 사이에 전투가 없다");
            Assert.That(Issues(s), Is.Empty);
            AssertEveryConsumer(classId + seed, Input(s), accepted: true);
        }

        [Test]
        public void D01_FailedCurseRoll_IsNotAnAcquisition()
        {
            // 상자를 열었지만 저주 확률(40%)이 빗나간 실제 런. 획득은 없어야 하고, 있다고 적으면 막는다.
            var s = Enumerable.Range(0, 40).Select(i => ChestRun("BEA", 1000L + i)).First(r =>
                r.Tel.Events.Any(e => e.EventId == "EVT_CURSED_CHEST" && e.SelectedOption == 1) && r.Tel.CardAcquisitions.All(a => a.CardId != "CUR_003"));
            string chest = s.Tel.Events.Single(e => e.EventId == "EVT_CURSED_CHEST").NodeId;
            Assert.That(Issues(s), Is.Empty);
            AssertEveryConsumer("확률 실패", Input(s), accepted: true);

            var next = s.Tel.CardAcquisitions.First(a => a.NodeId != chest);
            var invented = new OfficialCardAcquisition(next.InstanceId + 5000, "CUR_003", "Event", chest, next.BattlesBefore);
            AssertEveryConsumer("일어나지 않은 획득", Input(s, Observe(s.Tel, s.Tel.CardAcquisitions.Concat(new[] { invented }))), accepted: false);
        }

        [Test]
        public void D01_ObservationsThatMoveOrDropTheCurse_AreBlocked()
        {
            var s = ChestRun("NEC", 346L);
            var a = Curse(s);
            var r = s.Tel.CardRemovals.Single(x => x.InstanceId == a.InstanceId);
            OfficialCardAcquisition[] Acq(OfficialCardAcquisition to) => s.Tel.CardAcquisitions.Select(x => x == a ? to : x).ToArray();
            OfficialCardRemoval[] Rem(OfficialCardRemoval to) => s.Tel.CardRemovals.Select(x => x == r ? to : x).ToArray();
            var other = s.Tel.CardAcquisitions.First(x => x != a);
            var cases = new Dictionary<string, OfficialRunTelemetry>
            {
                ["획득 누락"] = Observe(s.Tel, s.Tel.CardAcquisitions.Where(x => x != a)),
                ["획득 노드를 제거 노드로"] = Observe(s.Tel, Acq(new OfficialCardAcquisition(a.InstanceId, a.CardId, a.Route, r.NodeId, a.BattlesBefore))),
                ["획득 노드를 이후 노드로"] = Observe(s.Tel, Acq(new OfficialCardAcquisition(a.InstanceId, a.CardId, a.Route, "F1-N5", a.BattlesBefore))),
                ["다른 개체의 획득"] = Observe(s.Tel, Acq(new OfficialCardAcquisition(other.InstanceId, a.CardId, a.Route, a.NodeId, a.BattlesBefore))),
                ["제거 누락"] = Observe(s.Tel, removals: s.Tel.CardRemovals.Where(x => x != r)),
                ["제거 노드를 획득 노드로"] = Observe(s.Tel, removals: Rem(new OfficialCardRemoval(r.InstanceId, r.CardId, r.Route, a.NodeId))),
                ["다른 개체의 제거"] = Observe(s.Tel, removals: Rem(new OfficialCardRemoval(other.InstanceId, r.CardId, r.Route, r.NodeId))),
                ["획득과 제거를 함께 지움"] = Observe(s.Tel, s.Tel.CardAcquisitions.Where(x => x != a), s.Tel.CardRemovals.Where(x => x != r))
            };
            foreach (var c in cases) AssertEveryConsumer(c.Key, Input(s, c.Value), accepted: false);
        }

        [Test]
        public void D01_SameDefinition_DifferentInstances_AreNotInterchangeable()
        {
            // 같은 카드를 두 번 얻은 실제 런. 두 개체의 번호를 서로 바꾸면 카드 이름·경로·덱 산술은 그대로지만 획득 시점이 틀린다.
            var s = ChestRun("NEC", 346L);
            var pair = s.Tel.CardAcquisitions.GroupBy(x => x.CardId).First(g => g.Select(x => x.NodeId).Distinct().Count() > 1).Take(2).ToArray();
            int At(OfficialCardAcquisition x) => x == pair[0] ? pair[1].InstanceId : x == pair[1] ? pair[0].InstanceId : x.InstanceId;
            var swapped = s.Tel.CardAcquisitions.Select(x => new OfficialCardAcquisition(At(x), x.CardId, x.Route, x.NodeId, x.BattlesBefore)).ToArray();
            AssertEveryConsumer("같은 카드의 개체 번호 교환", Input(s, Observe(s.Tel, swapped)), accepted: false);
        }

        /// <summary>실행 기록을 바꾼 결과. 관측은 원본 그대로이므로 기록과 관측이 어긋나거나 권위끼리 어긋난다.</summary>
        private static OfficialSimResult EditCommands(Sample s, Func<OfficialCommandExecutionRecord, OfficialCommandExecutionRecord> edit)
        {
            var copy = Clone(s.Result);
            for (int i = 0; i < copy.CommandExecutions.Count; i++) copy.CommandExecutions[i] = edit(copy.CommandExecutions[i]);
            return copy;
        }

        private static OfficialCommandExecutionRecord Issuer(Sample s, int instanceId) =>
            s.Result.CommandExecutions.First(c => c.BattleIndex < 0 && c.LastCardSequence >= instanceId);

        [Test]
        public void D01_ExecutionRecord_NamesTheCommandThatIssuedEachCard()
        {
            foreach (var s in new[] { ChestRun("NEC", 346L), ChestRun("BEA", 1008L) })
            {
                Assert.That(s.Result.CommandExecutions.All(c => c.LastCardSequence.HasValue == c.BattleIndex < 0), Is.True, "런 명령만 카드 번호를 적는다");
                foreach (var a in s.Tel.CardAcquisitions)
                    Assert.That(Issuer(s, a.InstanceId).NodeId, Is.EqualTo(a.NodeId), a.CardId + "#" + a.InstanceId);
                Assert.That(OfficialStateComparer.ValidateSimResult(s.Result, false).Issues, Is.Empty);

                // 마지막 카드를 만든 명령이 어디에도 없다고 똑같이 바꾸면 저장의 카드 번호 기록과 어긋난다.
                int top = s.Result.CommandExecutions.Max(c => c.LastCardSequence ?? 0);
                int before = s.Result.CommandExecutions.Where(c => c.LastCardSequence < top).Max(c => c.LastCardSequence.Value);
                Assert.That(OfficialStateComparer.ValidateSimResult(EditCommands(s, c => c.LastCardSequence == top ? With(c, ("LastCardSequence", before)) : c), false).Issues,
                    Has.Some.StartsWith("CardSequenceMismatchSave"));
            }
        }

        [Test]
        public void D01_ContradictingAuthorities_AreBlocked()
        {
            var s = ChestRun("NEC", 346L);
            var a = Curse(s);
            var issued = Issuer(s, a.InstanceId);
            var removal = s.Result.CommandExecutions.Single(c => c.BattleIndex < 0 && c.Command.RemoveCardInstanceId == a.InstanceId);

            // 폐기 기록과 제거 명령이 남아 있어도, 발급한 명령이 없으면 획득으로 인정하지 않는다.
            var unissued = EditCommands(s, c => c.LastCardSequence.HasValue ? With(c, ("LastCardSequence", null)) : c);
            Assert.That(Issues(s, result: unissued), Has.Some.Contains("AUTHORITY_CARD_WITHOUT_COMMAND:" + a.InstanceId));
            AssertEveryConsumer("발급 기록 없음", Input(s, result: unissued), accepted: false);

            // 상자가 아니라 제거 이벤트가 저주를 만들었다는 기록: 이후 노드의 발급을 앞 노드의 획득으로 쓰지 않는다.
            var later = EditCommands(s, c => c.BattleIndex < 0 && c.CommandIndex >= issued.CommandIndex && c.CommandIndex < removal.CommandIndex
                ? With(c, ("LastCardSequence", a.InstanceId - 1)) : c);
            Assert.That(Issues(s, result: later), Has.Some.Contains($"AUTHORITY_CARD_WITHOUT_COMMAND:{a.InstanceId}:CUR_003@{removal.NodeId}"));
            AssertEveryConsumer("이후 노드 발급", Input(s, result: later), accepted: false);

            // 같은 노드라도 카드를 줄 수 없는 명령(이동)이 만들었다는 기록은 보상 획득의 근거가 아니다.
            var reward = s.Tel.CardAcquisitions.First(x => x.Route == "BattleReward");
            var picked = Issuer(s, reward.InstanceId);
            var byEnter = EditCommands(s, c => c.BattleIndex < 0 && c.NodeId == reward.NodeId && c.CommandIndex < picked.CommandIndex
                ? With(c, ("LastCardSequence", reward.InstanceId)) : c);
            Assert.That(Issues(s, result: byEnter), Has.Some.StartsWith("AUTHORITY_CARD_GAIN_NOT_IN_REGISTRY:BattleReward:" + reward.NodeId));

            // 번호가 되돌아가는 기록.
            var reversed = EditCommands(s, c => c.CommandIndex == removal.CommandIndex ? With(c, ("LastCardSequence", 1)) : c);
            Assert.That(Issues(s, result: reversed), Has.Some.Contains("AUTHORITY_CARD_SEQUENCE_REVERSED"));

            // 획득보다 앞선 제거: 제거 명령을 상자보다 앞 명령에 붙인다.
            int early = s.Result.CommandExecutions.First(c => c.BattleIndex < 0 && c.CommandIndex > 1).CommandIndex;
            var misordered = EditCommands(s, c => c.CommandIndex == early ? With(c, ("Command", removal.Command))
                : c.CommandIndex == removal.CommandIndex ? With(c, ("Command", s.Result.CommandExecutions[early - 1].Command)) : c);
            Assert.That(Issues(s, result: misordered), Has.Some.Contains("AUTHORITY_CARD_REMOVED_BEFORE_GAIN:" + a.InstanceId));
        }

        [Test]
        public void D01_BattleDecks_MustAgreeWithTheLifecycle()
        {
            // 실행 기록이 말하는 보유 기간과 실제 전투의 시작 덱이 어긋나면 막는다.
            var s = ChestRun("NEC", 346L);
            var kept = s.Tel.CardAcquisitions.First(x => s.Tel.CardRemovals.All(r => r.InstanceId != x.InstanceId) && x.BattlesBefore < s.Result.Battles.Count);
            var gone = Curse(s);
            OfficialSimResult Deck(int battle, Func<string, string> change)
            {
                var copy = Clone(s.Result);
                var snap = copy.Battles[battle].InitialBattleSnapshot;
                copy.Battles[battle].InitialBattleSnapshot = With(snap, ("Sections", snap.Sections.Select(x => new KeyValuePair<string, string>(x.Key, x.Key.StartsWith("Deck.") ? change(x.Value) : x.Value)).ToList().AsReadOnly()));
                return copy;
            }
            string Without(string cards) => string.Join("|", cards.Split('|').Where(c => !c.StartsWith(kept.InstanceId + ":")));
            Assert.That(Issues(s, result: Deck(kept.BattlesBefore, x => x)), Is.Empty, "대조군");
            Assert.That(Issues(s, result: Deck(kept.BattlesBefore, Without)), Has.Some.Contains("AUTHORITY_BATTLE_DECK_CONTRADICTS_LIFECYCLE"), "얻은 카드가 덱에 없다");
            string extra = gone.InstanceId + ":CUR_003:x";
            Assert.That(Issues(s, result: Deck(gone.BattlesBefore, x => x.Length == 0 ? extra : x + "|" + extra)), Has.Some.Contains("AUTHORITY_BATTLE_DECK_CONTRADICTS_LIFECYCLE"), "지운 카드가 덱에 있다");
        }

        // ========== R-DEF-02 B04 왕관 파편 ==========

        /// <summary>왕관 파편을 실제로 붙인 Core 전투와 공식 수집기.</summary>
        private sealed class Arena
        {
            private readonly OfficialProductCatalog _catalog;
            private readonly OfficialBattleMeasurementCollector _collector;
            private readonly RecordingBattleEventSink _sink = new RecordingBattleEventSink();
            public readonly BattleContext Battle;
            private int _id = 500;

            public Arena(OfficialProductCatalog catalog, string encounter = null, int hp = 80, bool observed = true, bool owned = true)
            {
                _catalog = catalog;
                Battle = encounter == null
                    ? new BattleContext(93) { DataVersion = "RD18-V1.0", EnemyKits = new EnemyKitCatalog() }
                    : OfficialCombatSession.Create(catalog.Raw, encounter, 123);
                Battle.Cards = catalog.Cards;
                Battle.Player = new RuntimePlayer("P", hp, new RuntimeDeck(Array.Empty<RuntimeCard>(), Battle.Random));
                Battle.EventSink = _sink;
                if (owned)
                {
                    Battle.Relics.Add(Crown);
                    OfficialRelicEffects.Attach(Battle);
                }
                if (!observed) return;
                _collector = new OfficialBattleMeasurementCollector(catalog, 0, 5, "TEST", Array.Empty<string>(), owned ? new[] { Crown } : Array.Empty<string>(), Battle);
                Battle.MeasurementObserver = _collector;
            }

            public RuntimePlayer Player => Battle.Player;

            public RuntimeMonster Ally(int hp = 60)
            {
                var m = new RuntimeMonster("A" + ++_id, Filler, hp, 0, 0, null, false);
                Assert.That(Battle.Field.TrySummonAlly(m, Battle.Allies.Any() ? SlotPosition.Middle : SlotPosition.Front, Battle), Is.EqualTo(SummonResult.Placed));
                Battle.Queue.Process();
                return m;
            }

            public RuntimeEnemy Enemy(int hp = 60, params EnemyActionDef[] actions)
            {
                string kit = "K" + ++_id;
                Battle.EnemyKits.Add(kit, actions);
                var e = new RuntimeEnemy("E" + _id, kit, hp, 6, 0, false);
                Assert.That(Battle.Field.PlaceEnemy(e, Battle.Enemies.Any() ? SlotPosition.Middle : SlotPosition.Front, Battle), Is.True);
                return e;
            }

            public void Judge(Action<BattleContext> body) => Battle.ExecuteJudgment(new JudgmentInputRecord("Test"), c => { body(c); c.Queue.Process(); });
            public void Act(RuntimeEnemy enemy, IntentScope? scope = null, double value = 6) => Judge(c => EnemyAi.Execute(c, enemy, Aoe(value), null, scope));
            public void Shield(int amount) => Judge(c => c.RunWithOrigin(new StatusOrigin { Source = BattleEventSource.System },
                new BattleMeasurementSource(BattleMeasurementSourceKind.NodeBuff, "NB.PLAYER_SHIELD"), () => c.Player.Statuses.Apply(StatusType.Shield, amount, c)));

            public void Play(string id)
            {
                var card = _catalog.Cards.Get(id).CreateCard(++_id);
                card.IsFromRunDeck = true;
                Assert.That(Player.Deck.AddToHand(card), Is.True, id);
                Player.CurrentCrystal += card.Cost;
                Assert.That(Battle.PlayCard(card, null), Is.EqualTo(PlayResult.Ok), id);
            }

            public List<BattleEventRecord> Events => _sink.SnapshotBatches().SelectMany(b => b.Events).ToList();

            /// <summary>Core 한도 표시, 수집기의 발동, 수집기의 기회가 모두 기대와 같아야 한다.</summary>
            public void Expect(int count, string why)
            {
                var t = _collector.FinalizeBattle(Battle, new OfficialSimBattleRecord { EncounterId = "TEST", Kind = NodeKind.Boss, CoreOutcome = BattleOutcome.Victory }, "NEC", 1L);
                Assert.Multiple(() =>
                {
                    Assert.That(Battle.OfficialRelics.B04Used ? 1 : 0, Is.EqualTo(count), why + ": 전투 한도");
                    Assert.That(t.RelicTriggerCounts.TryGetValue(Crown, out int n) ? n : 0, Is.EqualTo(count), why + ": 발동");
                    Assert.That(t.RelicOpportunityIds.Contains(Crown) ? 1 : 0, Is.EqualTo(count), why + ": 기회");
                });
            }
        }

        private static EnemyActionDef Aoe(double value) => new EnemyActionDef { ActionId = "AOE", ActionType = "AoE", Value = value, Target = "All" };

        [Test]
        public void D02_PlayerAreaSkill_IsNotAnEnemyArea()
        {
            var a = new Arena(_catalog);
            RuntimeEnemy first = a.Enemy(), second = a.Enemy();
            a.Battle.StartPlayerTurn();
            a.Play(Shrapnel);
            Assert.That(first.CurrentHP < 60 && second.CurrentHP < 60, Is.True, "전제: 파편탄이 적 전체를 때렸다");
            Assert.That(a.Player.Shield, Is.Zero);
            a.Expect(0, "플레이어 광역 스킬");
        }

        [Test]
        public void D02_AllyAreaTrap_AndTheEnemyAreaItCancelled_DoNotTrigger()
        {
            var a = new Arena(_catalog);
            var foe = a.Enemy(4, Aoe(6)); // 몰이 그물 피해 4로 죽는다
            a.Enemy(60);
            a.Battle.StartPlayerTurn();
            a.Play(Net);
            a.Battle.EndPlayerTurn();
            Assert.That(foe.IsDead, Is.True, "전제: 광역을 선언한 적을 함정이 쓰러뜨렸다");
            Assert.That(a.Events.Count(e => e.Kind == BattleEventKind.TrapFired), Is.EqualTo(1));
            Assert.That((a.Player.CurrentHP, a.Player.Shield), Is.EqualTo((80, 0)), "선언한 광역은 실행되지 않았다");
            a.Expect(0, "아군 광역 함정·취소된 적 광역");
        }

        [Test]
        public void D02_AfterACancelledArea_TheNextRealEnemyAreaStillTriggers()
        {
            var a = new Arena(_catalog);
            a.Enemy(4, Aoe(6));
            a.Enemy(60, Aoe(6));
            a.Battle.StartPlayerTurn();
            a.Play(Net);
            a.Battle.EndPlayerTurn();
            Assert.That(a.Player.CurrentHP, Is.EqualTo(78), "뒤 적의 광역 6을 Shield 4가 받는다");
            var events = a.Events;
            int trapHit = events.FindLastIndex(e => e.Kind == BattleEventKind.DamageApplied && e.Source == BattleEventSource.Trap);
            int shield = events.FindIndex(e => e.TargetEntityId.HasValue && e.TargetEntityId.Equals(a.Player.EntityId) && e.Kind != BattleEventKind.DamageApplied && (e.DetailCode ?? "").Contains("Shield"));
            Assert.That(shield, Is.GreaterThan(trapHit), "Shield는 함정이 아니라 적 광역 직전에 준다");
            a.Expect(1, "취소 뒤 정상 적 광역");
        }

        [TestCase(true, false, TestName = "D02_InvinciblePlayer_DoesNotTrigger")]
        [TestCase(true, true, TestName = "D02_EveryTargetInvincible_DoesNotTrigger")]
        public void D02_Invincible(bool player, bool ally)
        {
            foreach (var scope in new[] { IntentScope.FullArea, IntentScope.PlayerOnly })
            {
                var a = new Arena(_catalog);
                var foe = a.Enemy();
                var unit = a.Ally();
                a.Player.Flags.Invincible = player;
                unit.Flags.Invincible = ally;
                a.Act(foe, scope);
                Assert.That((a.Player.CurrentHP, a.Player.Shield), Is.EqualTo((80, 0)), scope.ToString());
                Assert.That(unit.CurrentHP, Is.EqualTo(scope == IntentScope.FullArea && !ally ? 54 : 60), scope.ToString());
                a.Expect(0, "무적 " + scope);
            }
        }

        [Test]
        public void D02_AreaThatDoesNotReachThePlayer_DoesNotTrigger()
        {
            var monsters = new Arena(_catalog);
            var foe = monsters.Enemy();
            var ally = monsters.Ally();
            monsters.Act(foe, IntentScope.MonsterArea);
            Assert.That((ally.CurrentHP, monsters.Player.CurrentHP), Is.EqualTo((54, 80)), "전제: 몬스터만 맞았다");
            monsters.Expect(0, "몬스터 광역");

            foreach (var scope in new[] { IntentScope.FullArea, IntentScope.PlayerOnly })
            {
                var hidden = new Arena(_catalog);
                foe = hidden.Enemy();
                hidden.Ally();
                hidden.Player.Flags.Untargetable = true;
                hidden.Act(foe, scope);
                Assert.That(hidden.Player.CurrentHP, Is.EqualTo(80));
                hidden.Expect(0, "대상 지정 불가 플레이어 " + scope);

                var dead = new Arena(_catalog);
                foe = dead.Enemy();
                dead.Ally();
                dead.Player.CurrentHP = 0;
                dead.Act(foe, scope);
                Assert.That(dead.Player.Shield, Is.Zero);
                dead.Expect(0, "HP 0 플레이어 " + scope);
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void D02_AreaHitsOnThePlayer_NeedAnEnemySourceAndRealDamage(bool grouped)
        {
            void Area(Arena a, RuntimeUnit source) => a.Judge(c => c.Queue.EnqueueMain(grouped
                ? (BattleAction)new DamageGroupAction(new[] { new DamageGroupHit { Source = source, Target = c.Player, BaseDamage = 6, IsArea = true } })
                : new DamageAction { Source = source, Target = c.Player, BaseDamage = 6, IsArea = true }));

            // 플레이어·아군·출처 없는 광역은 플레이어를 맞혀도 적 광역이 아니다.
            var friendly = new Arena(_catalog);
            var ally = friendly.Ally();
            foreach (var source in new RuntimeUnit[] { friendly.Player, ally, null }) Area(friendly, source);
            Assert.That((friendly.Player.CurrentHP, friendly.Player.Shield), Is.EqualTo((62, 0)));
            friendly.Expect(0, "아군 출처");

            // 적 광역이라도 피해가 무효면 기회가 아니다.
            foreach (Action<RuntimePlayer> nullify in new Action<RuntimePlayer>[] { p => p.Flags.Invincible = true, p => p.Flags.Untargetable = true, p => p.CurrentHP = 0 })
            {
                var a = new Arena(_catalog);
                var foe = a.Enemy();
                nullify(a.Player);
                Area(a, foe);
                Assert.That(a.Player.Shield, Is.Zero);
                a.Expect(0, "무효 피해");
            }

            var real = new Arena(_catalog);
            Area(real, real.Enemy());
            Assert.That(real.Player.CurrentHP, Is.EqualTo(78));
            real.Expect(1, "대조군");
        }

        [Test]
        public void D02_EnemySingleTargetAttack_IsNotAnArea()
        {
            var a = new Arena(_catalog);
            var foe = a.Enemy();
            a.Judge(c => EnemyAi.Execute(c, foe, new EnemyActionDef { ActionType = "Attack", Value = 1 }, c.Player, null));
            a.Judge(c => EnemyAi.Execute(c, foe, new EnemyActionDef { ActionType = "LifeSteal", Value = 1 }, c.Player, null));
            Assert.That(a.Player.CurrentHP, Is.EqualTo(68));
            a.Expect(0, "단일 공격");
        }

        [TestCase(IntentScope.FullArea)]
        [TestCase(IntentScope.PlayerOnly)]
        public void D02_RealEnemyArea_GrantsShieldOncePerCombat(IntentScope scope)
        {
            var a = new Arena(_catalog);
            var foe = a.Enemy(); // ATK 6
            var ally = a.Ally();
            double value = scope == IntentScope.FullArea ? 6 : 1; // 둘 다 피해 6이다. 플레이어 전용은 ATK 배율을 쓴다
            a.Act(foe, scope, value);
            Assert.That((a.Player.CurrentHP, a.Player.Shield), Is.EqualTo((78, 0)), "6 − Shield 4");
            a.Act(foe, scope, value);
            Assert.That((a.Player.CurrentHP, a.Player.Shield), Is.EqualTo((72, 0)), "같은 전투의 다음 광역에는 주지 않는다");
            Assert.That(ally.CurrentHP, Is.EqualTo(scope == IntentScope.FullArea ? 48 : 60));
            a.Expect(1, scope.ToString());

            // 유물이 없으면 같은 광역이 그대로 들어온다.
            var none = new Arena(_catalog, owned: false);
            none.Act(none.Enemy(), scope, value);
            Assert.That(none.Player.CurrentHP, Is.EqualTo(74));
        }

        [TestCase(IntentScope.FullArea)]
        [TestCase(IntentScope.PlayerOnly)]
        public void D02_ShieldCap_DecidesTheLimit(IntentScope scope)
        {
            double value = scope == IntentScope.FullArea ? 6 : 1;
            var room = new Arena(_catalog);
            var foe = room.Enemy();
            room.Shield(98);
            room.Act(foe, scope, value);
            Assert.That((room.Player.CurrentHP, room.Player.Shield), Is.EqualTo((80, 93)), "98 + 1 − 6");
            room.Expect(1, "Shield 98");

            var full = new Arena(_catalog);
            foe = full.Enemy();
            full.Shield(99);
            full.Act(foe, scope, value);
            Assert.That(full.Player.Shield, Is.EqualTo(93));
            Assert.That(full.Battle.OfficialRelics.B04Used, Is.False, "늘어난 Shield가 없으면 한도를 쓰지 않는다");
            full.Act(foe, scope, value);
            Assert.That(full.Player.Shield, Is.EqualTo(91), "남은 한도는 다음 광역에 쓴다: 93 + 4 − 6");
            full.Expect(1, "Shield 99 다음 광역");
        }

        [Test]
        public void D02_AbyssKing_TriggersOnTheFirstAreaOnly_AcrossThePhaseChange()
        {
            var a = new Arena(_catalog, "ENC.F5.B1", hp: 500);
            var boss = a.Battle.Field.Boss;
            var areas = new List<int>();
            for (int round = 1; round <= 8; round++)
            {
                a.Battle.StartPlayerTurn();
                if (round == 5)
                {
                    a.Judge(c => c.Queue.EnqueueMain(new DamageAction { Target = boss, BaseDamage = boss.CurrentHP - 20, IgnoreDefense = true }));
                    Assert.That(a.Battle.BossPhaseOf(boss), Is.EqualTo(2));
                }
                bool area = a.Battle.Intents[boss].Single().ActionType == "AoE";
                Assert.That(a.Battle.OfficialRelics.B04Used, Is.EqualTo(areas.Count > 0), "라운드 " + round);
                a.Battle.EndPlayerTurn();
                if (area) areas.Add(round);
            }
            Assert.That(areas.Count, Is.EqualTo(2), "전제: 페이즈 전환 앞뒤로 광역이 한 번씩 나왔다");
            Assert.That(areas[0], Is.EqualTo(4));
            var shields = a.Events.Where(e => e.DetailCode != null && e.DetailCode.Contains("Shield") && e.TargetEntityId.HasValue && e.TargetEntityId.Equals(a.Player.EntityId)
                && e.Kind != BattleEventKind.DamageApplied && e.DeltaValue > 0).ToArray();
            Assert.That(shields.Length, Is.EqualTo(1), "Shield는 한 번만 받았다");
            a.Expect(1, "심연의 왕");
        }

        [Test]
        public void D02_ObservationDoesNotChangeTheBattle()
        {
            (int, int, int, bool, int, int) Fight(bool observed)
            {
                var a = new Arena(_catalog, "ENC.F5.B1", hp: 500, observed: observed);
                for (int round = 1; round <= 6; round++) { a.Battle.StartPlayerTurn(); a.Battle.EndPlayerTurn(); }
                return (a.Player.CurrentHP, a.Player.Shield, a.Battle.Field.Boss.CurrentHP, a.Battle.OfficialRelics.B04Used, a.Events.Count, a.Battle.Random.Next(0, 1000000));
            }
            var on = Fight(true);
            Assert.That(on.Item4, Is.True);
            Assert.That(Fight(false), Is.EqualTo(on));
        }

        /// <summary>수정 전에 5층 보스 밖에서 여러 번 오발동하던 실제 런. 공식 카탈로그에서 광역을 쓰는 적은 심연의 왕뿐이다.</summary>
        [TestCase("NEC", 66776L)]
        [TestCase("ELE", 33536L)]
        [TestCase("BEA", 66783L)]
        [TestCase("HOL", 315L)]
        public void D02_RealRuns_NeverTriggerOutsideTheAbyssKing(string classId, long seed)
        {
            var request = new OfficialSimRequest { ClassId = classId, Seed = seed };
            var policy = OfficialStrategyPolicies.CreateTempo(_catalog);
            var result = new OfficialCoreSimulator(_catalog).RunWithTelemetry(request, policy, out var tel);
            var owned = tel.Battles.Where(b => b.RelicIdsAtStart.Contains(Crown)).ToArray();
            Assert.That(owned, Is.Not.Empty, "전제: 왕관 파편을 얻은 런");
            foreach (var b in owned.Where(b => b.EncounterId != "ENC.F5.B1"))
                Assert.That((b.RelicOpportunityIds.Contains(Crown), b.RelicTriggerCounts.ContainsKey(Crown)), Is.EqualTo((false, false)), b.EncounterId);
            var input = new OfficialValidatedRunInput(result, request, policy, _catalog, telemetry: tel);
            var stat = Engine.Evaluate(new OfficialStatisticsEvaluationRequest { RequestId = "exec07-b04", Catalog = _catalog, Inputs = new[] { input } }).ByRelic.Single(r => r.RelicId == Crown);
            Assert.That(stat.OpportunityBattles, Is.EqualTo(owned.Count(b => b.EncounterId == "ENC.F5.B1" && b.RelicOpportunityIds.Contains(Crown))));
        }
    }
}
