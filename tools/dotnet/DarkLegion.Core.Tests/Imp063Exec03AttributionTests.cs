using System;
using System.Collections.Generic;
using System.Linq;
using DarkLegion.Core;
using DarkLegion.Sim;
using NUnit.Framework;

namespace DarkLegion.Core.Tests
{
    /// <summary>
    /// IMP-063 EXEC-03 PM-F01·F02. 기대값은 REVISION-DESIGN-01 §6.4.2·§6.4.5·§6.4.6의 표와 예시, 지시서의 숫자다.
    /// 카드·함정은 공식 카탈로그의 것을 쓰고 Core 전투를 실제로 움직여 "효과 → Core → 관측 → 집계"를 한 번에 본다.
    /// </summary>
    [TestFixture]
    [Category("IMP_063")]
    [Category("IMP_063_EXEC03")]
    public sealed class Imp063Exec03AttributionTests
    {
        private const string BearTrap = "RD15_C_BEA_TR01", DartTrap = "RD15_C_BEA_TR02", SmokeTrap = "RD15_C_COM_TR04", BraceTrap = "RD15_C_COM_TR02",
            BellTrap = "RD15_C_COM_TR03", ThornTrap = "RD15_C_COM_TR01";
        private const string PoisonSkill = "RD15_C_NEC_SK02", ShieldSkill = "RD15_C_NEC_SK01", CoverSkill = "RD15_C_COM_SS02", CrossSkill = "RD15_C_HOL_SK02";

        private static OfficialProductCatalog _catalog;
        private static OfficialCoreSimulator _sim;

        [OneTimeSetUp]
        public void Load()
        {
            _catalog = DesignDataFiles.LoadOfficial();
            _sim = new OfficialCoreSimulator(_catalog);
        }

        /// <summary>공식 카드로 움직이는 실제 Core 전투 하나와 거기에 붙은 수집기.</summary>
        private sealed class Arena
        {
            public readonly BattleContext Battle;
            public readonly OfficialBattleMeasurementCollector Collector;
            private int _id;

            public Arena(params string[] relics)
            {
                Battle = new BattleContext(93) { DataVersion = "RD18-V1.0", Cards = _catalog.Cards, EnemyKits = new EnemyKitCatalog() };
                Battle.Player = new RuntimePlayer("P", 80, new RuntimeDeck(new RuntimeCard[0], Battle.Random));
                Battle.EventSink = new RecordingBattleEventSink();
                foreach (string r in relics) Battle.Relics.Add(r);
                OfficialRelicEffects.Attach(Battle);
                Collector = new OfficialBattleMeasurementCollector(_catalog, 0, 1, "TEST", Array.Empty<string>(), relics, Battle);
                Battle.MeasurementObserver = Collector;
            }

            public RuntimeMonster Ally(int hp, int atk = 0, int def = 0, SlotPosition pos = SlotPosition.Front)
            {
                var m = new RuntimeMonster("A" + ++_id, "RD15_C_NEC_SM01", hp, atk, def, null, false);
                Assert.That(Battle.Field.TrySummonAlly(m, pos, Battle), Is.EqualTo(SummonResult.Placed));
                Battle.Queue.Process();
                return m;
            }

            public RuntimeEnemy Enemy(int hp, int atk, int def = 0, string action = "Attack", SlotPosition pos = SlotPosition.Front)
            {
                string kit = "K" + ++_id;
                Battle.EnemyKits.Add(kit, action == "Attack"
                    ? new EnemyActionDef { ActionId = "HIT", ActionType = "Attack", Value = 1 }
                    : new EnemyActionDef { ActionId = "BUFF", ActionType = "Buff", Status = "ATK_UP", Value = 1, Duration = 1 });
                var e = new RuntimeEnemy("E" + _id, kit, hp, atk, def, false);
                Assert.That(Battle.Field.PlaceEnemy(e, pos, Battle), Is.True);
                return e;
            }

            /// <summary>플레이어 턴을 열고, 자동 공격으로 수치가 바뀌지 않게 아군을 쉬게 한다.</summary>
            public void StartTurn()
            {
                Battle.StartPlayerTurn();
                foreach (var ally in Battle.Allies) ally.AttacksConsumedThisTurn += ally.RemainingAttacks;
            }

            public void Play(string id, RuntimeUnit target = null)
            {
                var card = Battle.Cards.Get(id).CreateCard(++_id);
                card.IsFromRunDeck = true;
                Assert.That(Battle.Player.Deck.AddToHand(card), Is.True, id);
                Battle.Player.CurrentCrystal += card.Cost;
                Assert.That(Battle.PlayCard(card, target), Is.EqualTo(PlayResult.Ok), id);
            }

            public void Judge(Action<BattleContext> body) => Battle.ExecuteJudgment(new JudgmentInputRecord("Test"), c => { body(c); c.Queue.Process(); });

            public OfficialBattleTelemetry Finish(NodeKind kind = NodeKind.Battle) =>
                Collector.FinalizeBattle(Battle, new OfficialSimBattleRecord { EncounterId = "TEST", Kind = kind, CoreOutcome = BattleOutcome.Victory }, "NEC", 1L);

            public Tcr1BattleEvaluation Evaluate()
            {
                var e = OfficialTcr1Engine.EvaluateBattle(Finish().Tcr1Input);
                Assert.That(e.IsValid, Is.True, string.Join("; ", e.Issues));
                return e;
            }
        }

        private static void AssertShares(IReadOnlyDictionary<Tcr1Category, long> map, long trap = 0, long magic = 0, long summon = 0, long other = 0) =>
            Assert.That(new[] { map[Tcr1Category.Trap], map[Tcr1Category.Magic], map[Tcr1Category.Summon], map[Tcr1Category.Other] },
                Is.EqualTo(new[] { trap, magic, summon, other }), "함정/마법/소환/기타");

        // ---------- F01: 실제 효과의 원천 ----------

        [Test]
        public void WeakShare_GoesToWhoeverAppliedIt_TrapOrSkill()
        {
            // 연막 통(함정)과 징벌의 십자가(스킬)는 같은 Weak를 건다. ATK 5 → floor(5 × 0.75) = 3, 몫 2.
            var trap = new Arena();
            trap.Ally(60);
            var caster = trap.Enemy(80, 5, action: "Buff");
            trap.StartTurn();
            trap.Play(SmokeTrap);
            trap.Battle.EndPlayerTurn();
            Assert.That(caster.Statuses.Has(StatusType.Weak), Is.True, "전제: 함정의 Weak가 남아 있다");
            trap.Judge(c => c.Queue.EnqueueMain(new DamageAction { Source = caster, Target = c.Allies[0], BaseDamage = 5 }));
            var t = trap.Evaluate();
            Assert.That(t.ProtectionByCategory[Tcr1Category.Trap], Is.EqualTo(2));
            Assert.That(t.ProtectionByCategory[Tcr1Category.Magic], Is.Zero);

            var skill = new Arena();
            skill.Ally(60);
            var foe = skill.Enemy(80, 5);
            skill.StartTurn();
            skill.Play(CrossSkill, foe);
            Assert.That(foe.Statuses.Has(StatusType.Weak), Is.True, "전제: 스킬의 Weak");
            skill.Judge(c => c.Queue.EnqueueMain(new DamageAction { Source = foe, Target = c.Allies[0], BaseDamage = 5 }));
            var s = skill.Evaluate();
            Assert.That(s.ProtectionByCategory[Tcr1Category.Magic], Is.EqualTo(2));
            Assert.That(s.ProtectionByCategory[Tcr1Category.Trap], Is.Zero);
        }

        [Test]
        public void TrapShield_CreditsOnlyWhatItAbsorbed()
        {
            // §6.4.5 예시: 버팀목 장치 Shield 7이 피해 5를 막으면 함정 5. 남은 2는 세지 않는다.
            var a = new Arena();
            var ally = a.Ally(5);
            a.Enemy(80, 5);
            a.StartTurn();
            a.Play(BraceTrap);
            a.Battle.EndPlayerTurn();
            Assert.That(ally.CurrentHP, Is.EqualTo(5), "전제: Shield가 전부 막았다");
            AssertShares(a.Evaluate().ProtectionByCategory, trap: 5);
        }

        [Test]
        public void PoisonTick_IsSplitByWhoAppliedTheStacks_EarliestFirst()
        {
            // §6.4.5 예시: 함정 Poison 3 뒤 스킬 Poison 2, 대상 HP 4 → 함정 3 / 마법 1.
            // 1라운드 틱(함정 3)이 HP 7을 4로 만들고, 2라운드 틱(5스택)이 남은 4를 가져간다.
            var a = new Arena();
            a.Ally(60);
            var enemy = a.Enemy(7, 1);
            a.StartTurn();
            a.Play(DartTrap);
            a.Battle.EndPlayerTurn();
            Assert.That((enemy.CurrentHP, enemy.Statuses.Stacks(StatusType.Poison)), Is.EqualTo((4, 3)), "전제: 함정 Poison 3이 한 번 돌았다");
            a.StartTurn();
            a.Play(PoisonSkill, enemy);
            Assert.That(enemy.Statuses.Stacks(StatusType.Poison), Is.EqualTo(5), "전제");
            a.Battle.EndPlayerTurn();
            Assert.That(enemy.CurrentHP, Is.LessThanOrEqualTo(0), "전제: 두 번째 틱으로 처치");
            var input = a.Finish().Tcr1Input;
            Assert.That(input.DamageRecords.Where(r => r.Turn == 2).Select(r => (r.Category, r.SourceId, r.EnemyHpLost)),
                Is.EqualTo(new[] { (Tcr1Category.Trap, DartTrap, 3), (Tcr1Category.Magic, PoisonSkill, 1) }));
            AssertShares(a.Evaluate().DamageByCategory, trap: 6, magic: 1);
        }

        [Test]
        public void TrapDamage_CountsRealLossOnly_AndCancelledAttackStaysReference()
        {
            // §6.4.5 예시: 곰덫 9가 HP 8·DEF 1 적(ATK 3)을 처치 → 함정 8, 취소된 공격 1회·예상 피해 3은 참고값.
            var a = new Arena();
            a.Ally(60);
            var enemy = a.Enemy(8, 3, 1);
            a.StartTurn();
            a.Play(BearTrap);
            a.Battle.EndPlayerTurn();
            Assert.That(enemy.IsDead, Is.True, "전제: 처치");
            var e = a.Evaluate();
            AssertShares(e.TotalByCategory, trap: 8);
            Assert.That(e.ReferenceMetrics.CancelledAttacks, Is.EqualTo(1));
            Assert.That(e.ReferenceMetrics.CancelledExpectedDamage, Is.EqualTo(3));
        }

        [Test]
        public void TrapVulnerable_IsReference_AndTheHitBelongsToTheAlly()
        {
            // §6.4.5 예시: 함정 Vulnerable 아래 아군 ATK 4 → 소환 5, 증폭 참고값 1.
            var a = new Arena();
            var ally = a.Ally(60, 4);
            a.StartTurn();
            a.Play(BellTrap);
            var first = a.Enemy(80, 1, pos: SlotPosition.Back);
            var summoned = new RuntimeEnemy("S", "NONE", 40, 1, 0, false);
            a.Judge(c => Assert.That(c.TrySummonEnemy(first, summoned), Is.True));
            Assert.That(summoned.Statuses.Has(StatusType.Vulnerable), Is.True, "전제: 함정의 Vulnerable");
            a.Judge(c => c.Queue.EnqueueMain(new DamageAction { Source = ally, Target = summoned, BaseDamage = 4 }));
            var e = a.Evaluate();
            AssertShares(e.DamageByCategory, trap: 3, summon: 5);
            Assert.That(e.ReferenceMetrics.VulnerableAmplification, Is.EqualTo(1));
        }

        [Test]
        public void NominalDamageAboveHp_CountsOnlyRealHpLoss()
        {
            var a = new Arena();
            var ally = a.Ally(60, 50);
            var enemy = a.Enemy(6, 1);
            a.StartTurn();
            a.Judge(c => c.Queue.EnqueueMain(new DamageAction { Source = ally, Target = enemy, BaseDamage = 50 }));
            AssertShares(a.Evaluate().DamageByCategory, summon: 6);
        }

        [Test]
        public void Overheal_CountsOnlyActualHeal()
        {
            var a = new Arena();
            var ally = a.Ally(20);
            var enemy = a.Enemy(80, 3);
            a.StartTurn();
            a.Judge(c => c.Queue.EnqueueMain(new DamageAction { Source = enemy, Target = ally, BaseDamage = 3 }));
            a.Play("RD15_C_HOL_HK02", ally); // 회복 8
            Assert.That(ally.CurrentHP, Is.EqualTo(20), "전제: 최대 HP까지 회복");
            AssertShares(a.Evaluate().ProtectionByCategory, magic: 3, summon: 3); // 회복 3 + 몸으로 받은 피해 3
        }

        [Test]
        public void MixedShield_IsConsumedInGrantOrder()
        {
            // 엄폐 4(먼저) → 어둠의 방벽 5. 둘 다 스킬이므로 원천 ID로 소비 순서를 본다: 피해 6 = 엄폐 4 + 방벽 2.
            var a = new Arena();
            var ally = a.Ally(60);
            var enemy = a.Enemy(80, 6);
            a.StartTurn();
            a.Play(CoverSkill, ally);
            a.Play(ShieldSkill, ally);
            a.Judge(c => c.Queue.EnqueueMain(new DamageAction { Source = enemy, Target = ally, BaseDamage = 6 }));
            var input = a.Finish().Tcr1Input;
            Assert.That(input.EnemyAttackRecords.Single().ShieldAllocations.Select(x => x.SourceId + ":" + x.Amount), Is.EqualTo(new[] { CoverSkill + ":4", ShieldSkill + ":2" }));
            Assert.That(OfficialTcr1Engine.EvaluateBattle(input).IsValid, Is.True);
        }

        [Test]
        public void MixedShield_TrapAfterSkill_SplitsAcrossCategories()
        {
            // 스킬 Shield 5를 받은 HP 1 아군이 피해 8을 맞는다: 치명이라 함정 Shield 7이 더해지고 스킬 5 → 함정 3 순서로 쓴다.
            var a = new Arena();
            var ally = a.Ally(1);
            a.Enemy(80, 8);
            a.StartTurn();
            a.Play(ShieldSkill, ally);
            a.Play(BraceTrap);
            a.Battle.EndPlayerTurn();
            Assert.That(ally.CurrentHP, Is.EqualTo(1), "전제: 전부 막았다");
            AssertShares(a.Evaluate().ProtectionByCategory, trap: 3, magic: 5);
        }

        [Test]
        public void FixedReduction_BelongsToTheRelic()
        {
            var a = new Arena(RelicIds.BossGraveKey);
            var ally = a.Ally(60);
            var enemy = a.Enemy(80, 8);
            a.StartTurn();
            a.Judge(c => c.Queue.EnqueueMain(new DamageAction { Source = enemy, Target = ally, BaseDamage = 8 }));
            int lost = 60 - ally.CurrentHP;
            Assert.That(lost, Is.LessThan(8), "전제: 고정 감소가 실제로 있었다");
            AssertShares(a.Evaluate().ProtectionByCategory, summon: lost, other: 8 - lost);
        }

        // ---------- F01: 불완전·불일치는 무효 ----------

        [Test]
        public void MissingDamageCallback_MakesTheRunInvalid()
        {
            var a = new Arena();
            var ally = a.Ally(60, 5);
            var enemy = a.Enemy(40, 1);
            a.Battle.MeasurementObserver = new DropFirstDamage(a.Collector);
            a.StartTurn();
            for (int i = 0; i < 2; i++) a.Judge(c => c.Queue.EnqueueMain(new DamageAction { Source = ally, Target = enemy, BaseDamage = 5 }));
            var input = a.Finish().Tcr1Input;
            Assert.That(input.HasCompleteCounterfactuals, Is.False);
            var e = OfficialTcr1Engine.EvaluateBattle(input);
            Assert.That(e.IsValid, Is.False);
            Assert.That(e.Issues, Has.Some.Contains("STATE_TRANSITION_MISMATCH_ENEMY_HP"));
        }

        [Test]
        public void AttributionThatDisagreesWithStateTransitions_IsInvalid()
        {
            var records = new[] { new Tcr1DamageRecord(Tcr1Category.Magic, 10, 0, "M") };
            Tcr1BattleInput Input(int actual) => new Tcr1BattleInput(0, "E", 10, 0, records, Array.Empty<Tcr1EnemyAttackRecord>(),
                stateTransitions: new Tcr1StateTransitionTotals(actual, 0, 0, 0, 0, 0));
            Assert.That(OfficialTcr1Engine.EvaluateBattle(Input(10)).IsValid, Is.True);
            Assert.That(OfficialTcr1Engine.EvaluateBattle(Input(9)).IsValid, Is.False);
        }

        [Test]
        public void TelemetryFromAnotherRun_IsRejected()
        {
            var policy = OfficialStrategyPolicies.CreateTempo(_catalog);
            OfficialValidatedRunInput Run(long resultSeed, long telemetrySeed)
            {
                OfficialSimRequest Req(long s) => new OfficialSimRequest { ClassId = "NEC", Seed = s, Scope = OfficialSimScope.SingleBattle, MaxFloor = 1 };
                var result = _sim.RunWithTelemetry(Req(resultSeed), policy, out var own);
                if (telemetrySeed != resultSeed) _sim.RunWithTelemetry(Req(telemetrySeed), policy, out own);
                return new OfficialValidatedRunInput(result, Req(resultSeed), policy, _catalog, telemetry: own);
            }
            OfficialStatisticsReport Eval(OfficialValidatedRunInput i) =>
                OfficialStatisticsEngine.Evaluate(new OfficialStatisticsEvaluationRequest { Catalog = _catalog, Inputs = new[] { i } });
            Assert.That(Eval(Run(2026, 2026)).Population.IsMeasurementValid, Is.True);
            var mixed = Eval(Run(2026, 2027));
            Assert.That(mixed.Population.Tcr1InvalidatedRuns, Is.EqualTo(1));
            Assert.That(mixed.Population.IsMeasurementValid, Is.False);
        }

        [TestCase(8, true, 0, false, 5, 0, 0, 0, 0, 0, 5)]
        [TestCase(10, true, 3, false, 5, 0, 0, 1, 0, 0, 4)]
        [TestCase(10, true, 2, true, 20, 3, 3, 2, 1, 3, 1)]
        [TestCase(8, false, 0, true, 3, 0, 0, 0, 0, 0, 3)]
        [TestCase(3, true, 2, true, 10, 1, 1, 1, 0, 1, 0)]
        public void OfficialBoundaryTable_IsReproduced(int atk, bool weak, int def, bool key, int hp, int shield, int w, int d, int f, int absorbed, int lost)
        {
            // §6.4.5 경계 표 (약화/DEF/고정/Shield/HP). 계산은 Core 피해식으로만 한다.
            int V(bool wk, int df, int flat) => DamageCalculator.AttackDamage(new DamageRequest { BaseDamage = atk, Multiplier = 1, AttackerWeak = wk, TargetDef = df, FlatReduction = flat });
            int v3 = V(weak, def, key ? 1 : 0);
            var rec = new Tcr1EnemyAttackRecord(V(false, 0, 0), V(weak, 0, 0), V(weak, def, 0), v3, hp, hp - lost, shield, shield - absorbed,
                isExecution: false, targetIsAllyMonster: true, cancelledBeforeExecution: false,
                weakCategory: Tcr1Category.Trap, defCategory: Tcr1Category.Magic, fixedRedCategory: Tcr1Category.Other, shieldCategory: Tcr1Category.Magic);
            var e = OfficialTcr1Engine.EvaluateBattle(new Tcr1BattleInput(0, "E", 0, 0, Array.Empty<Tcr1DamageRecord>(), new[] { rec }));
            Assert.That(e.IsValid, Is.True, string.Join(";", e.Issues));
            AssertShares(e.ProtectionByCategory, trap: w, magic: d + absorbed, summon: lost, other: f);
        }

        [Test]
        public void BossExecution_IsRecordedAsFullHpLossWithoutShares()
        {
            // BP.BOSS.B4의 처형을 실제 공식 보스전에서 찾는다.
            Tcr1EnemyAttackRecord execution = null;
            for (int seed = 1; seed <= 12 && execution == null; seed++)
            {
                var policy = OfficialStrategyPolicies.Create(OfficialStrategyPolicyIds.Survive, _catalog);
                _sim.RunBattleWithTelemetry(new OfficialBattleSimRequest { ClassId = "NEC", EncounterId = "ENC.F4.B1", RunSeed = seed, BattleSeed = seed }, policy, out var t);
                var input = t.Battles.Single().Tcr1Input;
                var e = OfficialTcr1Engine.EvaluateBattle(input);
                Assert.That(e.IsValid, Is.True, string.Join(";", e.Issues));
                execution = input.EnemyAttackRecords.FirstOrDefault(r => r.IsExecution);
            }
            Assert.That(execution, Is.Not.Null, "전제: 처형이 실제로 일어난 전투");
            Assert.That(execution.PostHp, Is.LessThanOrEqualTo(0));
            Assert.That(execution.PostShield, Is.EqualTo(execution.PreShield));
            Assert.That(execution.WeakAllocations, Is.Empty);
        }

        // ---------- F02: 전략 구간 ----------

        [TestCase("RD15_C_HOL_SK02")]
        [TestCase("RD15_C_BEA_GK06")]
        [TestCase("RD15_C_ELE_SK05")]
        [TestCase("RD15_C_ELE_GK08")]
        [TestCase("RD15_C_G13")]
        [TestCase("RD15_C_BEA_SK01")]
        public void SkillsThatHitEnemies_AreDirectDamage_EvenWhenComposite(string id) =>
            Assert.That(OfficialBattleMeasurementCollector.BuildDirectDamageSkillIds(_catalog), Does.Contain(id));

        [TestCase("RD15_C_NEC_SS01", Description = "사망 특성을 줄 뿐 카드가 때리지 않는다")]
        [TestCase("RD15_C_COM_TR03", Description = "함정은 스킬이 아니다")]
        [TestCase("RD15_C_COM_SS02")]
        [TestCase("RD15_C_BEA_SK02")]
        public void OtherCards_AreNotDirectDamageSkills(string id) =>
            Assert.That(OfficialBattleMeasurementCollector.BuildDirectDamageSkillIds(_catalog), Does.Not.Contain(id));

        [Test]
        public void AcquisitionByAnyRoute_ChangesTheSameStrategyFacts()
        {
            Tcr1RunStrategyContext Acquire(OfficialSimCommandKind route)
            {
                var run = NewRun();
                var c = new OfficialRunTelemetryCollector(_catalog);
                c.ObserveRun(run, null, "F1-N1");
                run.AddCard("RD15_C_HOL_SK02");
                run.AddCard("RD15_C_NEC_SM01");
                c.ObserveRun(run, route, "F1-N3");
                return c.Build(null).RunStrategyContext;
            }
            foreach (var route in new[] { OfficialSimCommandKind.ConfirmRewardCard, OfficialSimCommandKind.ShopBuyOffer, OfficialSimCommandKind.EventChooseCard, OfficialSimCommandKind.ConfirmSpecialRewardCard })
            {
                var x = Acquire(route);
                Assert.That((x.NewlyAcquiredMonsterCount, x.NewlyAcquiredDirectDamageSkillCount, x.HasDisallowedSkillForPureTrap), Is.EqualTo((1, 1, true)), route.ToString());
            }
        }

        private static RunState NewRun()
        {
            var meta = MetaSaveDTO.New();
            var start = _catalog.TryStartOfficialRun("EXEC03", 1L, "NEC", RunStartProfile.FromMeta(meta));
            Assert.That(start.Started, Is.True);
            return start.Run;
        }

        [Test]
        public void RealRuns_ReportEveryAcquiredCard_FromTheRunDeck()
        {
            // 최종 덱 = 시작 덱 + 획득 − 제거. 획득 기록이 어느 경로든 빠지면 최종 덱에 설명되지 않는 카드가 남는다.
            var r = _sim.RunWithTelemetry(new OfficialSimRequest { ClassId = "NEC", Seed = 3, Scope = OfficialSimScope.UpToFloor, MaxFloor = 2 },
                OfficialStrategyPolicies.CreateSynergy(_catalog), out var t);
            Assert.That(t.CardAcquisitions.Count, Is.GreaterThan(0));
            Assert.That(t.CardAcquisitions.Select(x => x.InstanceId), Is.Unique);
            Assert.That(t.CardAcquisitions.Where(x => x.Route.StartsWith("Other", StringComparison.Ordinal)), Is.Empty);
            var explained = NewRun().Deck.Select(c => c.CardId).Concat(t.CardAcquisitions.Select(x => x.CardId)).ToList();
            foreach (string id in r.FinalDeckCardIds) Assert.That(explained.Remove(id), Is.True, "설명되지 않는 카드 " + id);
        }

        private static Tcr1BattleInput Battle(int index, int monsters, int direct, int summoned, bool boss = false, bool won = true,
            Tcr1Category damageBy = Tcr1Category.Trap, int amount = 10, bool pursuing = true) =>
            new Tcr1BattleInput(index, "E" + index, amount, 0, new[] { new Tcr1DamageRecord(damageBy, amount, 0, "S") }, Array.Empty<Tcr1EnemyAttackRecord>(),
                strategyContext: new Tcr1BattleStrategyContext(index, 1 + index, monsters, 3, direct, summoned, pursuing, false),
                isBossBattle: boss, battleWon: won);

        [Test]
        public void PureTrapRun_SeparatesTransitionFromPureSegment()
        {
            var run = new Tcr1RunStrategyContext(0, 0, false, 0, 10, null);
            var e = OfficialTcr1Engine.EvaluateRun(new[]
            {
                Battle(0, 5, 1, 2, damageBy: Tcr1Category.Summon, amount: 90),
                Battle(1, 1, 0, 1, won: false),
                Battle(2, 0, 0, 0),
                Battle(3, 0, 0, 0, boss: true, amount: 7)
            }, run);
            Assert.That(e.StrategyClass, Is.EqualTo(Tcr1StrategyClass.PureTrap), "이행 구간의 소환 기여가 커도 순수 함정 판정이 먼저다");
            Assert.That(e.StrategyFormationBattleIndex, Is.EqualTo(2));
            Assert.That(e.StrategyFormationFloor, Is.EqualTo(3));
            Assert.That(e.Segments.Sum(s => s.BattleCount), Is.EqualTo(4), "구간이 겹치거나 빠지지 않는다");
            var pure = e.Segments.Single(s => s.Kind == Tcr1BattleSegmentKind.PureTrap);
            Assert.That(pure.BattleCount, Is.EqualTo(2));
            Assert.That(pure.ContributionByCategory[Tcr1Category.Trap], Is.EqualTo(17));
            Assert.That(pure.ContributionByCategory[Tcr1Category.Summon], Is.Zero);
            Assert.That(e.BossBattleCount, Is.EqualTo(1));
            Assert.That(e.BossContributionByCategory[Tcr1Category.Trap], Is.EqualTo(7), "보스전 기여는 런 전체와 따로");
            Assert.That(e.TotalByCategory[Tcr1Category.Trap], Is.EqualTo(27));
        }

        [TestCase(1, 0, false)]
        [TestCase(0, 1, false)]
        [TestCase(0, 0, true)]
        public void PureTrap_IsRefused_WhenTheRunAcquiredAnythingItMayNot(int monsters, int direct, bool disallowed)
        {
            var e = OfficialTcr1Engine.EvaluateRun(new[] { Battle(0, 0, 0, 0) }, new Tcr1RunStrategyContext(monsters, direct, disallowed, 0, 10, null));
            Assert.That(e.StrategyClass, Is.EqualTo(Tcr1StrategyClass.TrapFocused));
            Assert.That(e.StrategyFormationBattleIndex, Is.Null);
        }

        // ---------- §16: 관측은 전투를 바꾸지 않는다 ----------

        [Test]
        public void Observation_DoesNotChangeMixedSourceBattles()
        {
            (string state, long rng, int events) Play(bool observed)
            {
                var a = new Arena();
                if (!observed) a.Battle.MeasurementObserver = null;
                var front = a.Ally(12, 4);
                var enemy = a.Enemy(60, 9);
                a.Enemy(30, 3, action: "Buff", pos: SlotPosition.Middle);
                for (int turn = 0; turn < 3; turn++)
                {
                    a.Battle.StartPlayerTurn();
                    if (turn == 0) foreach (string id in new[] { DartTrap, SmokeTrap, BraceTrap }) a.Play(id);
                    if (turn == 1) a.Play(ThornTrap);
                    if (!front.IsDead) a.Play(ShieldSkill, front);
                    if (!enemy.IsDead) a.Play(PoisonSkill, enemy);
                    a.Battle.EndPlayerTurn();
                }
                var c = a.Battle;
                string Unit(RuntimeUnit u) => $"{u.DataId}:{u.CurrentHP}:{u.Shield}:{string.Join(",", Enum.GetValues(typeof(StatusType)).Cast<StatusType>().Select(s => u.Statuses.Stacks(s)))}";
                return (string.Join("|", c.Enemies.Cast<RuntimeUnit>().Concat(c.Allies).Append(c.Player).Select(Unit)) + $"#{c.Turn}#{c.Player.CurrentCrystal}#{c.Player.Deck.Hand.Count}",
                    c.Random.ConsumedCount, ((RecordingBattleEventSink)c.EventSink).SnapshotBatches().Sum(b => b.Events.Count));
            }
            var with = Play(true);
            Assert.That(with.events, Is.GreaterThan(20), "전제: 실제로 여러 효과가 일어났다");
            Assert.That(with, Is.EqualTo(Play(false)));
        }

        /// <summary>피해 측정 콜백 하나를 잃어버린 관측.</summary>
        private sealed class DropFirstDamage : IBattleMeasurementObserver
        {
            private readonly IBattleMeasurementObserver _inner;
            private bool _dropped;
            public DropFirstDamage(IBattleMeasurementObserver inner) { _inner = inner; }
            public void OnDamageApplied(in BattleDamageMeasurement m)
            {
                if (_dropped) _inner.OnDamageApplied(m);
                _dropped = true;
            }
            public void OnHealApplied(in BattleHealMeasurement m) => _inner.OnHealApplied(m);
            public void OnRelicTriggered(string relicId, int turn) => _inner.OnRelicTriggered(relicId, turn);
            public void OnRelicOpportunity(string relicId, int turn) => _inner.OnRelicOpportunity(relicId, turn);
            public void OnEnemyActionCancelled(string enemyId, int expectedDamage, string reason, int turn) => _inner.OnEnemyActionCancelled(enemyId, expectedDamage, reason, turn);
            public void OnStateChanged(in BattleStateChange c) => _inner.OnStateChanged(c);
            public void OnEventRecorded(BattleEventRecord e, int turn) => _inner.OnEventRecorded(e, turn);
        }
    }
}
