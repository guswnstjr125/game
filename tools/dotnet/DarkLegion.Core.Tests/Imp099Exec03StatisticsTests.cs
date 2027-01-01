using System;
using System.Collections.Generic;
using System.Linq;
using DarkLegion.Core;
using DarkLegion.Sim;
using NUnit.Framework;

namespace DarkLegion.Core.Tests
{
    /// <summary>
    /// IMP-099 EXEC-03 B-01의 통계 영향. 몬스터의 직접 공격 중독이 독안개 병을 발동시켰을 때
    /// 기본 중독은 소환, 유물이 더한 1은 기타(RD17-N06)로 나뉘고 독립 검산이 맞는지 본다 (REVISION-DESIGN-01 §6.4.2).
    /// </summary>
    [TestFixture]
    [Category("IMP_099")]
    [Category("IMP_063")]
    public sealed class Imp099Exec03StatisticsTests
    {
        private const string Vial = "RD17-N06";
        private static OfficialProductCatalog _catalog;

        /// <summary>RD-15 몬스터 표의 ATK. 실제로 줄어든 HP에서 기대값을 만들지 않는다 (EXEC-04 F07).</summary>
        private static readonly Dictionary<string, int> OfficialAtk = new Dictionary<string, int>
        {
            ["RD15_C_NEC_NM06"] = 3, ["RD15_C_NEC_NM07"] = 4, ["RD15_C_BEA_NM05"] = 3
        };

        [OneTimeSetUp]
        public void Load() => _catalog = DesignDataFiles.LoadOfficial();

        /// <summary>공식 몬스터 하나가 적 하나를 라운드마다 한 번씩 공격하는 전투.</summary>
        private static (OfficialBattleTelemetry Telemetry, RuntimeEnemy Enemy, int AttackDamage) Fight(string cardId, bool vial, int rounds, int startPoison = 0)
        {
            var relics = vial ? new[] { Vial } : new string[0];
            var battle = new BattleContext(99) { DataVersion = "RD18-V1.0", Cards = _catalog.Cards, EnemyKits = new EnemyKitCatalog() };
            battle.EnemyKits.Add("IDLE", new EnemyActionDef { ActionId = "BUFF", ActionType = "Buff", Status = "ATK_UP", Value = 1, Duration = 1 });
            battle.Player = new RuntimePlayer("P", 80, new RuntimeDeck(new RuntimeCard[0], battle.Random));
            battle.EventSink = new RecordingBattleEventSink();
            foreach (string id in relics) battle.Relics.Add(id);
            OfficialRelicEffects.Attach(battle);
            var collector = new OfficialBattleMeasurementCollector(_catalog, 0, 1, "TEST", Array.Empty<string>(), relics, battle);
            battle.MeasurementObserver = collector;
            var ally = MonsterFactory.FromCard(battle, _catalog.Cards.Get(cardId), null);
            Assert.That(battle.Field.TrySummonAlly(ally, SlotPosition.Front, battle), Is.EqualTo(SummonResult.Placed));
            battle.Queue.Process();
            var enemy = new RuntimeEnemy("E1", "IDLE", 300, 0, 0, false);
            Assert.That(battle.Field.PlaceEnemy(enemy, SlotPosition.Front, battle), Is.True);
            if (startPoison > 0) enemy.Statuses.Apply(StatusType.Poison, startPoison, battle);
            int hits = 0;
            for (int r = 0; r < rounds; r++)
            {
                battle.StartPlayerTurn();
                ally.SpawnRound = 0;
                Assert.That(battle.TryAttack(ally, enemy).Accepted, Is.True);
                hits += OfficialAtk[cardId]; // 적 DEF 0, 보정 없음: 한 번에 공식 ATK만큼
                battle.EndPlayerTurn();
            }
            var telemetry = collector.FinalizeBattle(battle, new OfficialSimBattleRecord { EncounterId = "TEST", Kind = NodeKind.Battle, CoreOutcome = BattleOutcome.Victory }, "NEC", 1L);
            return (telemetry, enemy, hits);
        }

        [TestCase("RD15_C_NEC_NM06", 1)]
        [TestCase("RD15_C_NEC_NM07", 1)]
        [TestCase("RD15_C_BEA_NM05", 1)]
        public void PoisonTicks_SplitBetweenTheMonsterAndTheVial(string cardId, int basePoison)
        {
            // 한 라운드: 공격 → 중독 기본 + 유물 1 → 라운드 종료 틱이 그만큼 피해를 준다.
            var (t, enemy, hits) = Fight(cardId, vial: true, rounds: 1);
            var e = OfficialTcr1Engine.EvaluateBattle(t.Tcr1Input);
            Assert.That(e.Issues, Is.Empty);
            Assert.That((e.IsValid, e.IndependentCrossCheckPassed), Is.EqualTo((true, true)), "독립 검산");
            Assert.That(e.DamageByCategory[Tcr1Category.Summon], Is.EqualTo(hits + basePoison), "기본 중독은 소환");
            Assert.That(e.DamageByCategory[Tcr1Category.Other], Is.EqualTo(1), "유물이 더한 1은 기타");
            Assert.That(e.DamageByCategory[Tcr1Category.Magic] + e.DamageByCategory[Tcr1Category.Trap], Is.Zero);
            Assert.That(300 - enemy.CurrentHP, Is.EqualTo(e.DamageByCategory.Values.Sum()), "실제 HP 감소와 합이 같다");
            Assert.That(t.Tcr1Input.DamageRecords.Where(r => r.Category == Tcr1Category.Other).Select(r => r.SourceId), Is.All.Contains(Vial));
            Assert.That(t.RelicTriggerCounts[Vial], Is.EqualTo(1));
            Assert.That(t.RelicOpportunityIds, Is.EqualTo(new[] { Vial }));
        }

        [Test]
        public void WithoutTheVial_EveryPoisonTickBelongsToTheMonster()
        {
            var (t, enemy, hits) = Fight("RD15_C_NEC_NM06", vial: false, rounds: 2);
            var e = OfficialTcr1Engine.EvaluateBattle(t.Tcr1Input);
            Assert.That(e.IsValid, Is.True);
            Assert.That(e.DamageByCategory[Tcr1Category.Summon], Is.EqualTo(hits + 1 + 2), "1라운드 틱 1 + 2라운드 틱 2");
            Assert.That(e.DamageByCategory[Tcr1Category.Other], Is.Zero);
            Assert.That(300 - enemy.CurrentHP, Is.EqualTo(hits + 3));
            Assert.That(t.RelicTriggerCounts.ContainsKey(Vial), Is.False);
        }

        [Test]
        public void ManyAttacks_CountOneTriggerAndOneOpportunity()
        {
            var (t, _, hits) = Fight("RD15_C_NEC_NM06", vial: true, rounds: 3);
            var e = OfficialTcr1Engine.EvaluateBattle(t.Tcr1Input);
            Assert.That(e.IsValid, Is.True);
            Assert.That(t.RelicTriggerCounts[Vial], Is.EqualTo(1));
            Assert.That(e.DamageByCategory[Tcr1Category.Other], Is.EqualTo(3), "유물 몫 1스택이 세 번 틱한다");
            Assert.That(e.DamageByCategory[Tcr1Category.Summon], Is.EqualTo(hits + 1 + 2 + 3));
        }

        [Test]
        public void AtTheCap_NoOpportunityAndNoTrigger()
        {
            var (t, enemy, _) = Fight("RD15_C_NEC_NM06", vial: true, rounds: 1, startPoison: 19);
            Assert.That(enemy.Statuses.Stacks(StatusType.Poison), Is.EqualTo(20));
            Assert.That(t.RelicTriggerCounts.ContainsKey(Vial), Is.False);
            Assert.That(t.RelicOpportunityIds, Does.Not.Contain(Vial));
        }

        /// <summary>같은 시드의 공식 런 두 번이 같은 통계를 낸다. 유물 발동 기록은 기회 기록을 넘지 않는다.</summary>
        [Test]
        public void OfficialRun_IsReproducible_AndTriggersNeverExceedOpportunities()
        {
            var sim = new OfficialCoreSimulator(_catalog);
            var policy = OfficialStrategyPolicies.CreateTempo(_catalog);
            string Run(out IReadOnlyList<OfficialBattleTelemetry> battles)
            {
                var request = new OfficialSimRequest { ClassId = "NEC", Seed = 20270101L, Scope = OfficialSimScope.UpToFloor, MaxFloor = 1 };
                var result = sim.RunWithTelemetry(request, policy, out var telemetry);
                var input = new OfficialValidatedRunInput(result, request, policy, _catalog, telemetry: telemetry);
                var report = OfficialStatisticsEngine.Evaluate(new OfficialStatisticsEvaluationRequest { Catalog = _catalog, Inputs = new[] { input } });
                Assert.That(report.Population.IsMeasurementValid, Is.True);
                battles = telemetry.Battles;
                return OfficialStatisticsEngine.ToCanonicalJson(report);
            }
            string first = Run(out var a);
            Assert.That(Run(out _), Is.EqualTo(first));
            Assert.That(a.Sum(b => b.RelicTriggerCounts.Values.Sum()), Is.GreaterThan(0), "발동이 하나도 없으면 아래 비교는 뜻이 없다");
            foreach (var battle in a)
                foreach (var pair in battle.RelicTriggerCounts)
                    Assert.That(battle.RelicOpportunityIds, Does.Contain(pair.Key), pair.Key);
        }
    }
}
