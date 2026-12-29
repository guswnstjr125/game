using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using DarkLegion.Core;

namespace DarkLegion.Sim
{
    /// <summary>시나리오 검사 1건: 기대값과 실제 Core 관측값.</summary>
    public sealed class DlHbeScenarioCheck
    {
        public string Name { get; }
        public string Expected { get; }
        public string Actual { get; }
        public bool Passed => string.Equals(Expected, Actual, StringComparison.Ordinal);

        public DlHbeScenarioCheck(string name, object expected, object actual)
        {
            Name = name;
            Expected = Convert.ToString(expected, CultureInfo.InvariantCulture) ?? "null";
            Actual = Convert.ToString(actual, CultureInfo.InvariantCulture) ?? "null";
        }
    }

    /// <summary>
    /// 직업 기믹의 실제 Core 실행 증거 (PM-F06). "전투가 오류 없이 끝남", "기믹이 일어남", "효과 결과가 맞음"은 서로 다른 사실이라 따로 적는다.
    /// </summary>
    public sealed class HClass01GimmickEvidence
    {
        public string ClassId { get; }
        public string Gimmick { get; }
        public string EncounterId { get; }
        public int BattleSeed { get; }
        public IReadOnlyList<string> DeckCardIds { get; }
        public bool RanWithoutError { get; }
        public int OccurrenceCount { get; }
        public IReadOnlyList<DlHbeScenarioCheck> Checks { get; }
        public bool Occurred => OccurrenceCount > 0;
        public bool EffectVerified => Occurred && Checks.Count > 0 && Checks.All(c => c.Passed);

        public HClass01GimmickEvidence(
            string classId, string gimmick, string encounterId, int battleSeed, IEnumerable<string> deckCardIds,
            bool ranWithoutError, int occurrenceCount, IEnumerable<DlHbeScenarioCheck> checks)
        {
            ClassId = classId;
            Gimmick = gimmick;
            EncounterId = encounterId;
            BattleSeed = battleSeed;
            DeckCardIds = OfficialSimFreeze.List(deckCardIds);
            RanWithoutError = ranWithoutError;
            OccurrenceCount = occurrenceCount;
            Checks = OfficialSimFreeze.List(checks);
        }

        public bool Verified => RanWithoutError && EffectVerified;

        public string Summary =>
            $"{Gimmick}@{EncounterId}:ranWithoutError={RanWithoutError},occurred={OccurrenceCount.ToString(CultureInfo.InvariantCulture)},effectVerified={EffectVerified},"
            + string.Join(",", Checks.Select(c => $"{c.Name}={c.Actual}"));
    }

    public static partial class DlHbeEvaluator
    {
        /// <summary>정해 둔 순서로만 행동하고, 명령마다 직전 상태를 남긴다. 고를 행동이 없으면 턴을 끝낸다.</summary>
        private sealed class ScriptedScenarioPolicy : IOfficialSimulationPolicy
        {
            private readonly Func<OfficialSimState, IReadOnlyList<OfficialSimCommand>, OfficialSimCommand> _choose;
            public List<(OfficialSimState State, OfficialSimCommand Chosen)> Trace { get; } = new List<(OfficialSimState, OfficialSimCommand)>();
            public string PolicyId => "dlhbe-scripted-scenario";
            public string PolicyVersion => "1.0";

            public ScriptedScenarioPolicy(Func<OfficialSimState, IReadOnlyList<OfficialSimCommand>, OfficialSimCommand> choose) => _choose = choose;

            public void BeginRun(OfficialSimRunContext context) { }
            public void BeginBattle(OfficialSimBattleContext context) => Trace.Clear();

            public OfficialSimCommand SelectCommand(OfficialSimState state, IReadOnlyList<OfficialSimCommand> legalCommands)
            {
                var legal = legalCommands.Where(c => c.Kind != OfficialSimCommandKind.Forfeit).ToArray();
                var chosen = (state.Battle != null ? _choose(state, legal) : null)
                    ?? legal.FirstOrDefault(c => c.Kind == OfficialSimCommandKind.EndTurn) ?? legal[0];
                Trace.Add((state, chosen));
                return chosen;
            }
        }

        private sealed class GimmickScenario
        {
            public string ClassId, Gimmick, EncounterId;
            public string[] Deck;
            /// <summary>전제가 빠진 덱. 같은 각본으로 돌리면 기믹이 0번이어야 한다.</summary>
            public string[] NegativeDeck;
            public BattleEventKind EventKind;
            public int MaxTurns;
            public Func<OfficialSimState, IReadOnlyList<OfficialSimCommand>, OfficialSimCommand> Script;
            public Func<OfficialProductCatalog, ScriptedScenarioPolicy, OfficialBattleEventEntry[], IEnumerable<DlHbeScenarioCheck>> Verify;
        }

        private const string CardPrefix = "RD15_C_";
        private const int ScenarioSeed = 2026;

        private static OfficialSimCommand Play(IReadOnlyList<OfficialSimCommand> legal, string cardId) =>
            legal.FirstOrDefault(c => c.Kind == OfficialSimCommandKind.PlayCard && c.CardId == cardId);

        private static OfficialSimSlotView[] AlliesOf(OfficialSimState s) =>
            s.Battle.Allies.Where(a => a.Occupied && !a.Hidden).ToArray();

        /// <summary>해당 카드를 쓴 직전·직후 상태. 쓰지 않았거나 직후 상태가 없으면 null.</summary>
        private static (OfficialSimState Before, OfficialSimState After)? AroundPlay(ScriptedScenarioPolicy p, string cardId)
        {
            int i = p.Trace.FindIndex(t => t.Chosen.Kind == OfficialSimCommandKind.PlayCard && t.Chosen.CardId == cardId);
            return i < 0 || i + 1 >= p.Trace.Count ? ((OfficialSimState, OfficialSimState)?)null : (p.Trace[i].State, p.Trace[i + 1].State);
        }

        private static string StatsOf(OfficialSimSlotView v) =>
            v == null ? "none" : string.Format(CultureInfo.InvariantCulture, "{0}/{1}/{2}", v.MaxHp, v.Atk, v.Def);

        /// <summary>공식 정의의 최대 HP/ATK/DEF. 진화 결과처럼 카드가 없는 몬스터는 몬스터 정의에서 읽는다.</summary>
        private static string OfficialStatsOf(OfficialProductCatalog catalog, string id)
        {
            var d = catalog.Cards.Get(id);
            if (d == null)
            {
                var m = catalog.Raw.Schema.RowsOf(SchemaTableNames.AllyMonsterDef).Single(r => r.Str("id") == id);
                return string.Format(CultureInfo.InvariantCulture, "{0}/{1}/{2}", m.Int("hp"), m.Int("atk"), m.Int("def"));
            }
            return string.Format(CultureInfo.InvariantCulture, "{0}/{1}/{2}", d.Hp, d.Atk, d.Def);
        }

        private static IReadOnlyList<GimmickScenario> GimmickScenarios()
        {
            const string necSoldier = CardPrefix + "NEC_SM01", necExtract = CardPrefix + "NEC_GK01";
            const string eleA = CardPrefix + "ELE_NM10", eleB = CardPrefix + "ELE_NM09", eleFuse = CardPrefix + "ELE_GK01", eleResult = CardPrefix + "ELE_FS01";
            const string beaSpider = CardPrefix + "BEA_NM12", beaEvolved = "RD15_M_BEA_EV03", beaPlain = CardPrefix + "BEA_SM01";
            const string holAlly = CardPrefix + "HOL_SM01", holRevive = CardPrefix + "HOL_RK02";

            return new[]
            {
                new GimmickScenario
                {
                    ClassId = "NEC", Gimmick = "Sacrifice", EncounterId = "ENC.F1.N1", EventKind = BattleEventKind.Sacrificed, MaxTurns = 2,
                    // 7장 중 5장을 뽑으므로 두 카드가 모두 첫 손패에 온다. 남은 2장은 영혼 추출의 드로우 몫이다.
                    Deck = new[] { necSoldier, necSoldier, necSoldier, necSoldier, necExtract, necExtract, necExtract },
                    NegativeDeck = new[] { necExtract, necExtract, necExtract, necExtract, necExtract, necExtract, necExtract },
                    Script = (s, legal) => s.Battle.Turn > 1 || s.Battle.Hand.Count(h => h.CardId == necExtract) == 0 ? null
                        : AlliesOf(s).Length == 0 && s.Battle.DiscardCount == 0 ? Play(legal, necSoldier) ?? Play(legal, necExtract)
                        : s.Battle.DiscardCount == 0 ? Play(legal, necExtract) : null,
                    Verify = (catalog, p, events) =>
                    {
                        var around = AroundPlay(p, necExtract);
                        var target = events.First(e => e.Kind == BattleEventKind.Sacrificed).TargetEntitySequence;
                        return new[]
                        {
                            new DlHbeScenarioCheck("alliesBefore", 1, around.HasValue ? AlliesOf(around.Value.Before).Length : -1),
                            new DlHbeScenarioCheck("alliesAfter", 0, around.HasValue ? AlliesOf(around.Value.After).Length : -1),
                            // 쓴 카드 1장이 빠지고 2장을 뽑는다.
                            new DlHbeScenarioCheck("handChange", 1, around.HasValue ? around.Value.After.Battle.Hand.Count - around.Value.Before.Battle.Hand.Count : -99),
                            new DlHbeScenarioCheck("damageOnSacrificed", 0, events.Count(e => e.Kind == BattleEventKind.DamageApplied && Equals(e.TargetEntitySequence, target)))
                        };
                    }
                },
                new GimmickScenario
                {
                    ClassId = "ELE", Gimmick = "Fusion", EncounterId = "ENC.F1.N1", EventKind = BattleEventKind.FusionExecuted, MaxTurns = 3,
                    Deck = new[] { eleA, eleA, eleB, eleB, eleFuse },
                    NegativeDeck = new[] { eleA, eleA, eleA, eleA, eleFuse },
                    Script = (s, legal) => s.Battle.Turn > 1 ? null
                        : Play(legal, eleFuse) is OfficialSimCommand fuse && AlliesOf(s).Length >= 2 ? fuse
                        : AlliesOf(s).All(a => a.DataId != eleA) && AlliesOf(s).All(a => a.DataId != eleResult) ? Play(legal, eleA)
                        : AlliesOf(s).All(a => a.DataId != eleB) && AlliesOf(s).All(a => a.DataId != eleResult) ? Play(legal, eleB) : null,
                    Verify = (catalog, p, events) =>
                    {
                        var around = AroundPlay(p, eleFuse);
                        var after = around.HasValue ? AlliesOf(around.Value.After) : Array.Empty<OfficialSimSlotView>();
                        var result = after.FirstOrDefault(a => a.DataId == eleResult);
                        return new[]
                        {
                            new DlHbeScenarioCheck("materialsRemoved", 2, events.Count(e => e.Kind == BattleEventKind.FusionMaterialRemoved)),
                            new DlHbeScenarioCheck("materialsLeftOnField", 0, after.Count(a => a.DataId == eleA || a.DataId == eleB)),
                            new DlHbeScenarioCheck("resultCreated", 1, after.Count(a => a.DataId == eleResult && a.FusionResult)),
                            new DlHbeScenarioCheck("resultMaxHpAtkDef", OfficialStatsOf(catalog, eleResult), StatsOf(result)),
                            new DlHbeScenarioCheck("materialsCountedAsDeath", 0, events.Count(e => e.Kind == BattleEventKind.UnitDied && e.EventIndex < events.First(x => x.Kind == BattleEventKind.FusionExecuted).EventIndex))
                        };
                    }
                },
                new GimmickScenario
                {
                    ClassId = "BEA", Gimmick = "Evolution", EncounterId = "ENC.F1.N1", EventKind = BattleEventKind.Evolved, MaxTurns = 5,
                    Deck = new[] { beaSpider, beaSpider, beaSpider, beaSpider, beaSpider },
                    // 어린 늑대는 성장의 씨앗으로 켜야만 자란다. 켜지 않으면 살아남아도 진화하지 않는다.
                    NegativeDeck = new[] { beaPlain, beaPlain, beaPlain, beaPlain, beaPlain },
                    Script = (s, legal) => s.Battle.Turn == 1 && AlliesOf(s).Length == 0 ? Play(legal, beaSpider) ?? Play(legal, beaPlain) : null,
                    Verify = (catalog, p, events) =>
                    {
                        var evolved = events.First(e => e.Kind == BattleEventKind.Evolved);
                        int i = p.Trace.FindIndex(t => AlliesOf(t.State).Any(a => a.DataId == beaEvolved));
                        var after = i < 0 ? null : AlliesOf(p.Trace[i].State).First(a => a.DataId == beaEvolved);
                        var before = i <= 0 ? null : AlliesOf(p.Trace[i - 1].State).FirstOrDefault(a => a.DataId == beaSpider);
                        int hpLost = before == null ? -1 : HpLostBetween(events, evolved.TargetEntitySequence);
                        return new[]
                        {
                            new DlHbeScenarioCheck("sameEntity", before?.UnitId ?? "missing", after?.UnitId ?? "missing"),
                            new DlHbeScenarioCheck("evolvedMaxHpAtkDef", OfficialStatsOf(catalog, beaEvolved), StatsOf(after)),
                            new DlHbeScenarioCheck("hpAfterEvolutionWithoutAutoHeal", catalog.Cards.Get(beaSpider).Hp - hpLost, after?.Hp ?? -1),
                            new DlHbeScenarioCheck("healEvents", 0, events.Count(e => e.Kind == BattleEventKind.Healed && Equals(e.TargetEntitySequence, evolved.TargetEntitySequence)))
                        };
                    }
                },
                new GimmickScenario
                {
                    ClassId = "HOL", Gimmick = "Revive", EncounterId = "ENC.F3.N1", EventKind = BattleEventKind.Revived, MaxTurns = 6,
                    // 죽은 카드가 버린 더미에 있어야 부활 후보다. 15장이면 3라운드까지 더미를 다시 섞지 않는다.
                    Deck = Enumerable.Repeat(holAlly, 5).Concat(Enumerable.Repeat(holRevive, 10)).ToArray(),
                    NegativeDeck = Enumerable.Repeat(holRevive, 15).ToArray(),
                    Script = (s, legal) => Play(legal, holRevive) ?? (s.Battle.Turn == 1 && AlliesOf(s).Length == 0 ? Play(legal, holAlly) : null),
                    Verify = (catalog, p, events) =>
                    {
                        var revived = events.First(e => e.Kind == BattleEventKind.Revived);
                        var around = AroundPlay(p, holRevive);
                        var before = around.HasValue ? AlliesOf(around.Value.Before) : Array.Empty<OfficialSimSlotView>();
                        var after = around.HasValue ? AlliesOf(around.Value.After) : Array.Empty<OfficialSimSlotView>();
                        return new[]
                        {
                            new DlHbeScenarioCheck("diedBeforeRevive", true, events.Any(e => e.Kind == BattleEventKind.UnitDied && e.EventIndex < revived.EventIndex)),
                            new DlHbeScenarioCheck("aliveChange", 1, after.Length - before.Length),
                            new DlHbeScenarioCheck("revivedMaxHpAtkDef", OfficialStatsOf(catalog, holAlly), StatsOf(after.LastOrDefault())),
                            new DlHbeScenarioCheck("newEntity", true, revived.TargetEntitySequence.HasValue && !events.Any(e => e.Kind == BattleEventKind.UnitDied && e.EventIndex < revived.EventIndex && Equals(e.TargetEntitySequence, revived.TargetEntitySequence))),
                            new DlHbeScenarioCheck("reviveCardExhausted", 1, around.HasValue ? around.Value.After.Battle.ExhaustCount - around.Value.Before.Battle.ExhaustCount : -1)
                        };
                    }
                }
            };
        }

        /// <summary>진화 전까지 그 개체가 실제로 잃은 HP 합.</summary>
        private static int HpLostBetween(OfficialBattleEventEntry[] events, int? target)
        {
            int until = events.First(e => e.Kind == BattleEventKind.Evolved).EventIndex;
            return events.Where(e => e.Kind == BattleEventKind.DamageApplied && e.EventIndex < until && Equals(e.TargetEntitySequence, target)).Sum(e => Math.Abs(e.DeltaValue ?? 0));
        }

        /// <summary>직업 기믹을 실제 공식 Core 전투로 일으키고 결과를 확인한다. <paramref name="removePrerequisite"/>면 전제를 뺀 대조 전투다.</summary>
        public static HClass01GimmickEvidence EvaluateClassGimmick(OfficialCoreSimulator simulator, string classId, bool removePrerequisite = false)
        {
            if (simulator == null) throw new ArgumentNullException(nameof(simulator));
            var sc = GimmickScenarios().Single(s => s.ClassId == classId);
            string[] deck = removePrerequisite ? sc.NegativeDeck : sc.Deck;
            var policy = new ScriptedScenarioPolicy(sc.Script);
            var res = simulator.RunScenarioBattle(ScenarioRequest(classId, sc.EncounterId, sc.MaxTurns), policy, run => ReplaceDeck(run, deck), out var tel);
            var events = res.Battles.Count > 0 && res.Battles[0].EventLog != null ? res.Battles[0].EventLog.Events.ToArray() : Array.Empty<OfficialBattleEventEntry>();
            int count = events.Count(e => e.Kind == sc.EventKind);
            return new HClass01GimmickEvidence(
                classId, sc.Gimmick, sc.EncounterId, ScenarioSeed, deck, RanWithoutError(res, tel), count,
                count > 0 ? sc.Verify(simulator.Catalog, policy, events) : Array.Empty<DlHbeScenarioCheck>());
        }

        private static OfficialBattleSimRequest ScenarioRequest(string classId, string encounterId, int maxTurns) => new OfficialBattleSimRequest
        {
            ClassId = classId,
            EncounterId = encounterId,
            RunSeed = ScenarioSeed,
            BattleSeed = ScenarioSeed,
            MaxBattleTurnsSafetyLimit = maxTurns,
            MaxActionsPerTurnSafetyLimit = 200
        };

        internal static void ReplaceDeck(RunState run, IEnumerable<string> cardIds)
        {
            run.Deck.Clear();
            foreach (string id in cardIds) run.AddCard(id);
        }

        /// <summary>오류·불법 명령 없이 실행됐고 귀속 관측에도 빈틈이 없었는가. 기믹이 일어났다는 뜻은 아니다.</summary>
        private static bool RanWithoutError(OfficialSimResult res, OfficialRunTelemetry tel) =>
            res.Outcome != OfficialSimOutcome.SimulationError && res.Outcome != OfficialSimOutcome.IllegalCommand && res.IllegalCommandAttempts == 0
            && tel != null && tel.Battles.Count == 1 && tel.Battles[0].Tcr1Input.HasCompleteCounterfactuals && !tel.Battles[0].Tcr1Input.HasEmergencyStop;
    }
}
