using System;
using System.Collections.Generic;
using System.Linq;
using DarkLegion.Core;
using DarkLegion.Sim;
using NUnit.Framework;

namespace DarkLegion.Core.Tests
{
    /// <summary>
    /// IMP-099 EXEC-04 F07. 기대값은 공식 ATK·특성 수치(아래 표)와 입력(DEF·Shield·취약·공격 순서)만으로 손 공식에서 구한다.
    /// 실제 HP 감소나 제품 계산기에서 기대값을 만들지 않는다. 같은 판정기에 망가뜨린 관측을 넣어 실패하는지도 본다.
    /// </summary>
    [TestFixture]
    [Category("IMP_099")]
    [Category("IMP_063")]
    public sealed class Imp099Exec04StatisticsTests
    {
        private const string Vial = "RD17-N06", Rat = "RD15_M_NEC_NM06", Rotten = "RD15_M_NEC_NM07", Viper = "RD15_M_BEA_NM05",
            Skeleton = "RD15_M_NEC_TK03", Spider = "RD15_M_BEA_EV03", Plain = "RD15_M_NEC_NM01";

        /// <summary>RD-15 몬스터 표: 공격력과 직접 공격 후 부여하는 중독.</summary>
        private static readonly Dictionary<string, (int Atk, int Poison)> Official = new Dictionary<string, (int, int)>
        {
            [Rat] = (3, 1), [Rotten] = (4, 1), [Viper] = (3, 1), [Skeleton] = (1, 1), [Spider] = (3, 2), [Plain] = (2, 0)
        };

        private static OfficialProductCatalog _catalog;

        [OneTimeSetUp]
        public void Load() => _catalog = DesignDataFiles.LoadOfficial();

        private sealed class Setup
        {
            public string Monster;
            public bool HasVial;
            public int Def, Shield, StartPoison;
            public bool Vulnerable;
            /// <summary>라운드마다 차례로 때리는 적 번호.</summary>
            public int[][] Attacks = { new[] { 0 } };
        }

        /// <summary>통계가 말해야 하는 것 전부. 관측과 기대를 같은 모양으로 만들어 견준다.</summary>
        private sealed class Facts
        {
            public List<string> Hits = new List<string>(), Ticks = new List<string>(), StatusEvents = new List<string>();
            public int Summon, Other, Effective, Triggers;
            public bool Opportunity;
        }

        private sealed class Observed
        {
            public List<Tcr1DamageRecord> Damage;
            public List<(string Enemy, int Delta, string Source, bool OwnActor)> Poison;
            public Dictionary<string, int> Triggers;
            public HashSet<string> Opportunities;
            public int HbeDamage;
            public Tcr1BattleInput Input;
        }

        // ---------- 기대값: 손 공식 ----------

        private static Facts Expect(Setup s)
        {
            var (atk, poison) = Official[s.Monster];
            int enemies = s.Attacks.SelectMany(a => a).Max() + 1;
            var own = new int[enemies]; var relic = new int[enemies];
            var grants = Enumerable.Range(0, enemies).Select(_ => new List<int>()).ToArray(); // 부여마다 따로 귀속한다 (TCR-1 FIFO)
            var f = new Facts();
            bool spent = false;
            foreach (var round in s.Attacks)
            {
                bool poisoned = false; // 라운드 1회
                foreach (int at in round)
                {
                    int hit = Math.Max(1, (atk - s.Def) * (s.Vulnerable ? 5 : 4) / 4); // 취약 ×1.25, 버림
                    f.Hits.Add(at + ":" + hit);
                    f.Summon += hit;
                    int room = 20 - s.StartPoison - own[at] - relic[at];
                    int added = poisoned ? 0 : Math.Min(poison, room);
                    if (added == 0) continue;
                    poisoned = true;
                    own[at] += added;
                    grants[at].Add(added);
                    int extra = s.HasVial && !spent && room > added ? 1 : 0;
                    if (extra == 1) { spent = true; relic[at]++; f.Triggers = 1; f.Opportunity = true; }
                    f.StatusEvents.Add(at + ":+" + (added + extra) + ":Trigger:own");
                }
                for (int i = 0; i < enemies; i++)
                {
                    foreach (int g in grants[i]) f.Ticks.Add(i + ":Summon:" + g);
                    if (relic[i] > 0) f.Ticks.Add(i + ":Other:" + relic[i]);
                    f.Summon += own[i]; f.Other += relic[i];
                }
            }
            f.Effective = f.Summon + f.Other;
            return f;
        }

        // ---------- 관측 ----------

        private static Observed Fight(Setup s)
        {
            var relics = s.HasVial ? new[] { Vial } : new string[0];
            var battle = new BattleContext(99) { DataVersion = "RD18-V1.0", Cards = _catalog.Cards, EnemyKits = new EnemyKitCatalog() };
            battle.EnemyKits.Add("IDLE", new EnemyActionDef { ActionId = "BUFF", ActionType = "Buff", Status = "ATK_UP", Value = 1, Duration = 1 });
            battle.Player = new RuntimePlayer("P", 80, new RuntimeDeck(new RuntimeCard[0], battle.Random));
            var sink = new RecordingBattleEventSink();
            battle.EventSink = sink;
            foreach (string id in relics) battle.Relics.Add(id);
            OfficialRelicEffects.Attach(battle);
            var collector = new OfficialBattleMeasurementCollector(_catalog, 0, 1, "TEST", Array.Empty<string>(), relics, battle);
            battle.MeasurementObserver = collector;
            var ally = s.Monster == Skeleton
                ? OfficialTokenDefinition.FromRow(Row(SchemaTableNames.AllyMonsterDef, Skeleton), Row).Create(battle)
                : MonsterFactory.FromCard(battle, _catalog.Cards.Get(_catalog.MonsterIdToRuntimeCardId[s.Monster]), null);
            Assert.That(battle.Field.TrySummonAlly(ally, SlotPosition.Middle, battle), Is.EqualTo(SummonResult.Placed));
            battle.Queue.Process();
            var at = new[] { SlotPosition.Front, SlotPosition.Middle };
            var enemies = Enumerable.Range(0, s.Attacks.SelectMany(a => a).Max() + 1).Select(i =>
            {
                var e = new RuntimeEnemy("E" + i, "IDLE", 300, 0, s.Def, false);
                Assert.That(battle.Field.PlaceEnemy(e, at[i], battle), Is.True);
                if (s.StartPoison > 0) e.Statuses.Apply(StatusType.Poison, s.StartPoison, battle);
                return e;
            }).ToArray();
            foreach (var round in s.Attacks)
            {
                battle.StartPlayerTurn();
                ally.SpawnRound = 0;
                foreach (var e in enemies)
                {
                    if (s.Shield > 0) e.Statuses.Apply(StatusType.Shield, s.Shield, battle);
                    if (s.Vulnerable) e.Statuses.Apply(StatusType.Vulnerable, 1, battle);
                }
                ally.BonusAttacksThisTurn += round.Length - 1;
                foreach (int i in round) Assert.That(battle.TryAttack(ally, enemies[i]).Accepted, Is.True);
                battle.EndPlayerTurn();
            }
            var t = collector.FinalizeBattle(battle, new OfficialSimBattleRecord { EncounterId = "TEST", Kind = NodeKind.Battle, CoreOutcome = BattleOutcome.Victory }, "NEC", 1L);
            return new Observed
            {
                Damage = t.Tcr1Input.DamageRecords.ToList(), Input = t.Tcr1Input, HbeDamage = t.ActualEnemyEffectiveDamage,
                Triggers = t.RelicTriggerCounts.ToDictionary(p => p.Key, p => p.Value), Opportunities = new HashSet<string>(t.RelicOpportunityIds),
                Poison = sink.SnapshotAllEvents().Where(e => e.Kind == BattleEventKind.StatusChanged && e.DetailCode.StartsWith("Poison#", StringComparison.Ordinal) && e.DeltaValue > 0)
                    .Select(e => (Array.FindIndex(enemies, x => Equals(x.EntityId, e.TargetEntityId)).ToString(), e.DeltaValue.Value, e.Source.ToString(), Equals(e.ActorEntityId, ally.EntityId))).ToList()
            };
        }

        private static DataRow Row(string table, string id) => _catalog.Raw.Schema.RowsOf(table).FirstOrDefault(r => r.Str("id") == id);

        // ---------- 판정 ----------

        private static List<string> Judge(Setup s, Observed o)
        {
            var e = Expect(s);
            var bad = new List<string>();
            void Same(string what, object expected, object actual) { if (!Equals(expected.ToString(), actual.ToString())) bad.Add(what + ": 기대 " + expected + " / 실제 " + actual); }
            string Join(IEnumerable<string> items) => string.Join(" ", items);
            int Sum(Tcr1DamageRecord r) => r.EnemyHpLost + r.EnemyShieldBroken;
            Same("직접 공격 피해", Join(e.Hits.Select(h => h.Substring(2))), Join(o.Damage.Where(r => !r.IsFifoStatusTick).Select(r => Sum(r).ToString())));
            Same("중독 틱 귀속", Join(e.Ticks.Select(t => t.Substring(2)).OrderBy(t => t, StringComparer.Ordinal)),
                Join(o.Damage.Where(r => r.IsFifoStatusTick).Select(r => r.Category + ":" + Sum(r)).OrderBy(t => t, StringComparer.Ordinal)));
            foreach (var r in o.Damage)
            {
                if (r.Category == Tcr1Category.Summon && r.SourceId?.Contains(s.Monster.Substring(7)) != true) bad.Add("소환 몫의 출처: " + r.SourceId);
                if (r.Category == Tcr1Category.Other && r.SourceId?.Contains(Vial) != true) bad.Add("유물 몫의 출처: " + r.SourceId);
            }
            Same("중독 사건", Join(e.StatusEvents), Join(o.Poison.Select(p => p.Enemy + ":+" + p.Delta + ":" + p.Source + ":" + (p.OwnActor ? "own" : "other"))));
            Same("유물 발동", e.Triggers == 0 ? "" : Vial + "=" + e.Triggers, Join(o.Triggers.Select(p => p.Key + "=" + p.Value)));
            Same("유물 기회", e.Opportunity ? Vial : "", Join(o.Opportunities));
            var i = o.Input;
            var evaluated = OfficialTcr1Engine.EvaluateBattle(new Tcr1BattleInput(i.BattleIndex, i.EncounterId, i.TotalEnemyLostHp, i.TotalEnemyShieldBroken, o.Damage, i.EnemyAttackRecords,
                i.ReferenceMetrics, i.HasEmergencyStop, i.HasMissingSource, i.HasCompleteCounterfactuals, i.HealRecords, i.StrategyContext, i.StateTransitions, i.Identity, i.IsBossBattle, i.BattleWon, i.ObservationIssues));
            if (!evaluated.IsValid || !evaluated.IndependentCrossCheckPassed) bad.Add("TCR-1 독립 검산 실패: " + string.Join(",", evaluated.Issues));
            Same("TCR-1 소환/기타/마법/함정", e.Summon + "/" + e.Other + "/0/0", string.Join("/", new[] { Tcr1Category.Summon, Tcr1Category.Other, Tcr1Category.Magic, Tcr1Category.Trap }.Select(c => evaluated.DamageByCategory[c])));
            Same("DL-HBE 유효 피해", e.Effective, o.HbeDamage);
            return bad;
        }

        // ---------- 정상 ----------

        private static IEnumerable<TestCaseData> Normal()
        {
            foreach (string m in new[] { Rat, Rotten, Viper, Skeleton, Spider })
                foreach (bool vial in new[] { false, true })
                    yield return new TestCaseData(m, vial).SetArgDisplayNames(m, vial ? "병 보유" : "병 없음");
        }

        [TestCaseSource(nameof(Normal))]
        public void EveryDirectAttackPoisonTrait_MatchesTheHandFormula(string monster, bool vial)
        {
            Assert.That(Official[monster].Atk, Is.EqualTo(Row(SchemaTableNames.AllyMonsterDef, monster).Int("atk")), "표가 공식 정의와 같다");
            Assert.That(Official[monster].Poison, Is.EqualTo(Row(SchemaTableNames.EffectDef, "EFF.MON." + monster.Substring(7).Replace('_', '.')).Int("amount")));
            foreach (var s in new[]
            {
                new Setup { Monster = monster, HasVial = vial },
                new Setup { Monster = monster, HasVial = vial, Def = 1, Attacks = new[] { new[] { 0 }, new[] { 0 }, new[] { 0 } } },
                new Setup { Monster = monster, HasVial = vial, Shield = 2, Attacks = new[] { new[] { 0 }, new[] { 0 } } },
                new Setup { Monster = monster, HasVial = vial, Def = 1, Vulnerable = true },
                new Setup { Monster = monster, HasVial = vial, Attacks = new[] { new[] { 0, 0 } } }, // 둘째 공격은 라운드 한도 소진
                new Setup { Monster = monster, HasVial = vial, Attacks = new[] { new[] { 0 }, new[] { 1 } } }, // 유물은 첫 적에게만
                new Setup { Monster = monster, HasVial = vial, Attacks = new[] { new[] { 0, 1 }, new[] { 1, 0 } } },
            })
                Assert.That(Judge(s, Fight(s)), Is.Empty, $"DEF {s.Def} Shield {s.Shield} 취약 {s.Vulnerable} 공격 {string.Join("|", s.Attacks.Select(a => string.Join(",", a)))}");
        }

        [Test]
        public void AnAttackWithoutPoison_GivesNoOpportunityAndNoTrigger()
        {
            var s = new Setup { Monster = Plain, HasVial = true, Attacks = new[] { new[] { 0 }, new[] { 0 } } };
            Assert.That(Row(SchemaTableNames.AllyMonsterDef, Plain).Int("atk"), Is.EqualTo(Official[Plain].Atk));
            Assert.That(Judge(s, Fight(s)), Is.Empty);
        }

        /// <summary>상한에서 실제로 더해지지 않으면 유물 한도도 쓰지 않는다: 다음 적에게 여전히 발동한다.</summary>
        [TestCase(Rat, 19, 0)]
        [TestCase(Rat, 18, 1)]
        [TestCase(Spider, 18, 0)]
        [TestCase(Spider, 17, 1)]
        public void AtTheCap_TheVialCountsOnlyWhenItReallyAdds(string monster, int existing, int triggers)
        {
            var s = new Setup { Monster = monster, HasVial = true, StartPoison = existing };
            Assert.That(Expect(s).Triggers, Is.EqualTo(triggers), "기대값 공식");
            var o = Fight(s);
            Assert.That(o.Triggers.TryGetValue(Vial, out int n) ? n : 0, Is.EqualTo(triggers));
            Assert.That(o.Opportunities.Contains(Vial), Is.EqualTo(triggers == 1));
            Assert.That(o.Poison.Select(p => p.Delta), Is.EqualTo(new[] { Official[monster].Poison + triggers }));
        }

        // ---------- 판정기 반례: 틀린 관측은 반드시 걸린다 ----------

        private static Tcr1DamageRecord Copy(Tcr1DamageRecord r, Tcr1Category? category = null, int add = 0, string source = null) =>
            new Tcr1DamageRecord(category ?? r.Category, r.EnemyHpLost + add, r.EnemyShieldBroken, source ?? r.SourceId, r.IsFifoStatusTick, r.StatusKind, r.Turn, r.Sequence);

        private static readonly Dictionary<string, (Action<Observed> Break, string Caught)> Broken = new Dictionary<string, (Action<Observed>, string)>
        {
            ["빈 발동 목록"] = (o => o.Triggers.Clear(), "유물 발동"),
            ["빈 기회 목록"] = (o => o.Opportunities.Clear(), "유물 기회"),
            ["발동 두 번"] = (o => o.Triggers[Vial]++, "유물 발동"),
            ["다른 유물 발동"] = (o => { o.Triggers.Remove(Vial); o.Triggers["RD17-N05"] = 1; }, "유물 발동"),
            ["기본 피해 +1"] = (o => o.Damage[0] = Copy(o.Damage[0], add: 1), "직접 공격 피해"),
            ["공격 기록 누락"] = (o => o.Damage.RemoveAt(0), "직접 공격 피해"),
            ["공격 기록 중복"] = (o => o.Damage.Insert(0, o.Damage[0]), "직접 공격 피해"),
            ["유물 몫을 소환으로"] = (o => Swap(o, r => r.Category == Tcr1Category.Other, r => Copy(r, Tcr1Category.Summon)), "중독 틱 귀속"),
            ["기본 중독을 기타로"] = (o => Swap(o, r => r.Category == Tcr1Category.Summon && r.IsFifoStatusTick, r => Copy(r, Tcr1Category.Other)), "중독 틱 귀속"),
            ["유물 출처 ID가 다름"] = (o => Swap(o, r => r.Category == Tcr1Category.Other, r => Copy(r, source: "Relic:RD17-N05")), "유물 몫의 출처"),
            ["중독 사건 중복"] = (o => o.Poison.Add(o.Poison[0]), "중독 사건"),
            ["중독 사건 누락"] = (o => o.Poison.Clear(), "중독 사건"),
            ["중독 사건 행위자 없음"] = (o => o.Poison[0] = (o.Poison[0].Enemy, o.Poison[0].Delta, "System", false), "중독 사건"),
            ["DL-HBE 피해 불일치"] = (o => o.HbeDamage++, "DL-HBE"),
        };

        private static void Swap(Observed o, Func<Tcr1DamageRecord, bool> which, Func<Tcr1DamageRecord, Tcr1DamageRecord> with)
        {
            int i = o.Damage.FindIndex(r => which(r));
            Assert.That(i, Is.GreaterThanOrEqualTo(0), "전제: 바꿀 기록이 있다");
            o.Damage[i] = with(o.Damage[i]);
        }

        private static IEnumerable<string> BrokenNames() => Broken.Keys;

        [TestCaseSource(nameof(BrokenNames))]
        public void AWrongObservation_IsCaught(string name)
        {
            var s = new Setup { Monster = Rat, HasVial = true, Attacks = new[] { new[] { 0 }, new[] { 0 } } };
            var o = Fight(s);
            Assert.That(Judge(s, o), Is.Empty, "망가뜨리기 전에는 정상");
            Broken[name].Break(o);
            Assert.That(Judge(s, o), Has.Some.Contains(Broken[name].Caught), name);
        }

        /// <summary>F11: 불 정령의 화상도 소환 몫이다. 소환한 개체와 변환한 개체가 같다.</summary>
        [Test]
        public void FireSpiritBurn_BelongsToTheSummonCategory()
        {
            const string fire = "RD15_M_ELE_NM05"; // ATK 3, 직접 공격마다 화상 1
            var battle = new BattleContext(99) { DataVersion = "RD18-V1.0", Cards = _catalog.Cards, EnemyKits = new EnemyKitCatalog() };
            battle.EnemyKits.Add("IDLE", new EnemyActionDef { ActionId = "BUFF", ActionType = "Buff", Status = "ATK_UP", Value = 1, Duration = 1 });
            battle.Player = new RuntimePlayer("P", 80, new RuntimeDeck(new RuntimeCard[0], battle.Random));
            battle.EventSink = new RecordingBattleEventSink();
            var collector = new OfficialBattleMeasurementCollector(_catalog, 0, 1, "TEST", Array.Empty<string>(), new string[0], battle);
            battle.MeasurementObserver = collector;
            var ally = MonsterFactory.FromCard(battle, _catalog.Cards.Get(_catalog.MonsterIdToRuntimeCardId[fire]), null);
            Assert.That(battle.Field.TrySummonAlly(ally, SlotPosition.Middle, battle), Is.EqualTo(SummonResult.Placed));
            battle.Queue.Process();
            var enemy = new RuntimeEnemy("E", "IDLE", 300, 0, 0, false);
            battle.Field.PlaceEnemy(enemy, SlotPosition.Front, battle);
            battle.StartPlayerTurn();
            ally.SpawnRound = 0;
            Assert.That(battle.TryAttack(ally, enemy).Accepted, Is.True);
            battle.EndPlayerTurn();
            var t = collector.FinalizeBattle(battle, new OfficialSimBattleRecord { EncounterId = "TEST", Kind = NodeKind.Battle, CoreOutcome = BattleOutcome.Victory }, "ELE", 1L);
            var e = OfficialTcr1Engine.EvaluateBattle(t.Tcr1Input);
            Assert.That(e.IsValid, Is.True);
            Assert.That(t.Tcr1Input.DamageRecords.Select(r => (r.Category, r.EnemyHpLost, r.IsFifoStatusTick)), Is.EqualTo(new[] { (Tcr1Category.Summon, 3, false), (Tcr1Category.Summon, 1, true) }));
            Assert.That(t.ActualEnemyEffectiveDamage, Is.EqualTo(4));
        }
    }
}
