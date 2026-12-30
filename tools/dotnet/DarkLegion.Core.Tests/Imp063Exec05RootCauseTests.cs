using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DarkLegion.Core;
using DarkLegion.Sim;
using NUnit.Framework;
using Engine = DarkLegion.Sim.OfficialStatisticsEngine;

namespace DarkLegion.Core.Tests
{
    /// <summary>
    /// IMP-063 EXEC-05 4개 수정군(A: 관측 권위·무결성, B: 유물 발동 기회·분모, C: DL-HBE 실행 상태·경계, D: 결정적 JSON·출력)
    /// 근본 원인 반례 및 수정군 간 통합 검증 스위트.
    /// </summary>
    [TestFixture]
    [Category("IMP_063")]
    [Category("IMP_063_EXEC05")]
    public sealed class Imp063Exec05RootCauseTests
    {
        private const string BellTrap = "RD15_C_COM_TR03";
        private OfficialProductCatalog _catalog;
        private OfficialCoreSimulator _sim;

        [OneTimeSetUp]
        public void OneTimeSetUp()
        {
            _catalog = DesignDataFiles.LoadOfficial();
            _sim = new OfficialCoreSimulator(_catalog);
        }

        // ========== 수정군 A: 실제 관측 자료의 권위 및 무결성 (A01~A10) ==========

        [Test]
        public void A01_A02_A07_UnvisitedShopAcquisitionOrRemovalOnRealRunIsRejectedInStatsAndCrn()
        {
            var policy = OfficialStrategyPolicies.CreateTempo(_catalog);
            var req = new OfficialSimRequest { ClassId = "BEA", Seed = 2026L, Scope = OfficialSimScope.SingleBattle, MaxFloor = 1 };
            var res = _sim.RunWithTelemetry(req, policy, out var tel);

            // A01: 첫 전투(F1-N1) 실행에 방문하지 않은 2층 상점(F2-N6) 획득 기록 연결
            var fakeAcqTel = new OfficialRunTelemetry(
                tel.Battles, tel.RunStrategyContext, tel.CardOffers,
                cardAcquisitions: tel.CardAcquisitions.Concat(new[] { new OfficialCardAcquisition(90001, BellTrap, "Shop", "F2-N6", 1) }),
                events: tel.Events, nodeBuffs: tel.NodeBuffs,
                shopSealOpportunities: tel.ShopSealOpportunities, shopSealTriggers: tel.ShopSealTriggers,
                startingRelicIds: tel.StartingRelicIds, cardRemovals: tel.CardRemovals);
            var fakeAcqInput = new OfficialValidatedRunInput(res, req, policy, _catalog, telemetry: fakeAcqTel);
            var repAcq = Engine.Evaluate(new OfficialStatisticsEvaluationRequest
            {
                RequestId = "exec05-a01",
                Catalog = _catalog,
                Inputs = new[] { fakeAcqInput }
            });
            Assert.That(repAcq.Population.Tcr1InvalidatedRuns, Is.EqualTo(1), "미방문 상점 획득 기록이 붙은 런은 무효화되어야 한다");
            Assert.That(repAcq.Population.ValidResults, Is.EqualTo(0));
            Assert.That(repAcq.Population.IsMeasurementValid, Is.False);

            // A02: 방문하지 않은 3층(F3-N6) 카드 제거 기록 연결
            var fakeRemTel = new OfficialRunTelemetry(
                tel.Battles, tel.RunStrategyContext, tel.CardOffers,
                cardAcquisitions: tel.CardAcquisitions,
                events: tel.Events, nodeBuffs: tel.NodeBuffs,
                shopSealOpportunities: tel.ShopSealOpportunities, shopSealTriggers: tel.ShopSealTriggers,
                startingRelicIds: tel.StartingRelicIds,
                cardRemovals: new[] { new OfficialCardRemoval(90001, BellTrap, "Shop", "F3-N6") });
            var fakeRemInput = new OfficialValidatedRunInput(res, req, policy, _catalog, telemetry: fakeRemTel);
            var repRem = Engine.Evaluate(new OfficialStatisticsEvaluationRequest
            {
                RequestId = "exec05-a02",
                Catalog = _catalog,
                Inputs = new[] { fakeRemInput }
            });
            Assert.That(repRem.Population.Tcr1InvalidatedRuns, Is.EqualTo(1), "미방문 층 제거 기록이 붙은 런은 무효화되어야 한다");
            Assert.That(repRem.Population.ValidResults, Is.EqualTo(0));
            Assert.That(repRem.Population.IsMeasurementValid, Is.False);

            // A07 + §10.1: 무효 관측은 CRN 비교에서도 제외되고 JSON에 제외 사유가 보존되어야 한다
            var realInput = new OfficialValidatedRunInput(res, req, policy, _catalog, telemetry: tel);
            var crn = Engine.CompareCrnInputs("FinalHp", "ScopedRun", "Real", "Tampered", "unvisited shop",
                new[] { realInput }, new[] { fakeAcqInput }, (i, v) => i.Result.FinalHp);
            Assert.That(crn.ValidPairCount, Is.EqualTo(0));
            Assert.That(crn.IneligibleResultCount, Is.EqualTo(1));
            Assert.That(crn.Diagnostics, Has.Some.Contains("INELIGIBLE_B"));

            var repWithCrn = Engine.Evaluate(new OfficialStatisticsEvaluationRequest
            {
                RequestId = "exec05-a07-json",
                Catalog = _catalog,
                Inputs = new[] { fakeAcqInput },
                CrnComparisons = new[] { crn }
            });
            string json = Engine.ToCanonicalJson(repWithCrn);
            using var doc = JsonDocument.Parse(json);
            Assert.That(doc.RootElement.GetProperty("population").GetProperty("tcr1InvalidatedRuns").GetInt32(), Is.EqualTo(1));
            Assert.That(doc.RootElement.GetProperty("crnComparisons")[0].GetProperty("ineligibleResultCount").GetInt32(), Is.EqualTo(1));
            Assert.That(doc.RootElement.GetProperty("crnComparisons")[0].GetProperty("diagnostics").GetArrayLength(), Is.GreaterThan(0));
        }

        [Test]
        public void A03_A04_SameObjectReferenceContradictoryStrategyContextIsRejected()
        {
            var policy = OfficialStrategyPolicies.CreateTempo(_catalog);
            var req = new OfficialSimRequest { ClassId = "NEC", Seed = 2026L, Scope = OfficialSimScope.SingleBattle, MaxFloor = 1 };
            var res = _sim.RunWithTelemetry(req, policy, out var tel);

            // EndDeckTotalCount는 실제 결과와 같지만 EndDeckMonsterCount/NewlyAcquiredMonsterCount가 실제 실행과 모순되는 컨텍스트
            var contradictoryCtx = new Tcr1RunStrategyContext(
                newlyAcquiredMonsterCount: 7,
                newlyAcquiredDirectDamageSkillCount: 0,
                hasDisallowedSkillForPureTrap: false,
                endDeckMonsterCount: res.FinalDeckCardIds.Count + 5,
                endDeckTotalCount: res.FinalDeckCardIds.Count,
                battleContexts: tel.RunStrategyContext.BattleContexts);

            // A04: telemetry.RunStrategyContext와 input.RunStrategyContext가 동일 객체 참조(ReferenceEquals == true)
            var badTel = new OfficialRunTelemetry(
                tel.Battles, contradictoryCtx, tel.CardOffers, tel.CardAcquisitions, tel.Events, tel.NodeBuffs,
                tel.ShopSealOpportunities, tel.ShopSealTriggers, tel.StartingRelicIds, tel.CardRemovals);
            var inp = new OfficialValidatedRunInput(res, req, policy, _catalog, runStrategyContext: contradictoryCtx, telemetry: badTel);

            var rep = Engine.Evaluate(new OfficialStatisticsEvaluationRequest
            {
                RequestId = "exec05-a04",
                Catalog = _catalog,
                Inputs = new[] { inp }
            });
            Assert.That(rep.Population.Tcr1InvalidatedRuns, Is.EqualTo(1), "동일 객체 참조라도 실제 실행과 모순되는 전략 컨텍스트는 거부되어야 한다");
            Assert.That(rep.Population.ValidResults, Is.EqualTo(0));
            Assert.That(rep.Population.IsMeasurementValid, Is.False);
        }

        [Test]
        public void A05_A06_SpoofedStartingRelicsOnRealG2RunAndMissingObservationAreRejected()
        {
            var policy = OfficialStrategyPolicies.CreateTempo(_catalog);
            var req = new OfficialSimRequest { ClassId = "NEC", Seed = 2026L, Scope = OfficialSimScope.SingleBattle, MaxFloor = 1 };
            var res = _sim.RunWithTelemetry(req, policy, out var tel);
            Assert.That(res.FinalRelicIds, Does.Contain(RelicIds.StarterCrown), "실제 NEC 공식 런은 G2 시작 유물을 보유해야 한다");

            // A05: 실제 G2 런에 G0(빈 목록) 또는 G1(일반 유물) 시작 유물 관측을 위조 연결
            var spoofedG0Tel = new OfficialRunTelemetry(
                tel.Battles, tel.RunStrategyContext, tel.CardOffers, tel.CardAcquisitions, tel.Events, tel.NodeBuffs,
                tel.ShopSealOpportunities, tel.ShopSealTriggers, startingRelicIds: Array.Empty<string>(), cardRemovals: tel.CardRemovals);
            var spoofedG1Tel = new OfficialRunTelemetry(
                tel.Battles, tel.RunStrategyContext, tel.CardOffers, tel.CardAcquisitions, tel.Events, tel.NodeBuffs,
                tel.ShopSealOpportunities, tel.ShopSealTriggers, startingRelicIds: new[] { RelicIds.NormalBoneCharm }, cardRemovals: tel.CardRemovals);
            var missingTel = new OfficialRunTelemetry(
                tel.Battles, tel.RunStrategyContext, tel.CardOffers, tel.CardAcquisitions, tel.Events, tel.NodeBuffs,
                tel.ShopSealOpportunities, tel.ShopSealTriggers, startingRelicIds: null, cardRemovals: tel.CardRemovals);

            var spoofG0Inp = new OfficialValidatedRunInput(res, req, policy, _catalog, telemetry: spoofedG0Tel);
            var spoofG1Inp = new OfficialValidatedRunInput(res, req, policy, _catalog, telemetry: spoofedG1Tel);
            var missingInp = new OfficialValidatedRunInput(res, req, policy, _catalog, telemetry: missingTel);

            var repG0 = Engine.Evaluate(new OfficialStatisticsEvaluationRequest { RequestId = "a05-g0", Catalog = _catalog, Inputs = new[] { spoofG0Inp } });
            var repG1 = Engine.Evaluate(new OfficialStatisticsEvaluationRequest { RequestId = "a05-g1", Catalog = _catalog, Inputs = new[] { spoofG1Inp } });
            Assert.That(repG0.Population.Tcr1InvalidatedRuns, Is.EqualTo(1), "실제 G2 런에 G0 시작 유물 위조는 거부되어야 한다");
            Assert.That(repG1.Population.Tcr1InvalidatedRuns, Is.EqualTo(1), "실제 G2 런에 G1 시작 유물 위조는 거부되어야 한다");

            var armG0 = StartingRelicArmEvidence.From(spoofG0Inp);
            var armG1 = StartingRelicArmEvidence.From(spoofG1Inp);
            var armMissing = StartingRelicArmEvidence.From(missingInp);
            Assert.That(armG0.IsTcr1Valid, Is.False);
            Assert.That(armG0.StartingRelicIds, Is.Null, "실제 실행과 모순되는 위조 G0 시작 유물은 근거로 채택되면 안 된다");
            Assert.That(armG1.IsTcr1Valid, Is.False);
            Assert.That(armG1.StartingRelicIds, Is.Null);
            Assert.That(armMissing.StartingRelicIds, Is.Null, "A06: 시작 유물 관측 누락은 정상 G0로 변환되면 안 된다");
        }

        [Test]
        public void A08_RealMultiNodeOfficialRunsPassIntegrityChecksWithoutFalsePositives()
        {
            var policy = OfficialStrategyPolicies.CreateTempo(_catalog);
            var req = new OfficialSimRequest { ClassId = "BEA", Seed = 2026L, Scope = OfficialSimScope.UpToFloor, MaxFloor = 2 };
            var res = _sim.RunWithTelemetry(req, policy, out var tel);
            var inp = new OfficialValidatedRunInput(res, req, policy, _catalog, telemetry: tel);

            var rep = Engine.Evaluate(new OfficialStatisticsEvaluationRequest
            {
                RequestId = "exec05-a08-real",
                Catalog = _catalog,
                Inputs = new[] { inp }
            });
            Assert.That(rep.Population.IsMeasurementValid, Is.True, string.Join(";", rep.Population.MeasurementInvalidationReasons));
            Assert.That(rep.Population.ValidResults, Is.EqualTo(1));
            Assert.That(rep.Population.Tcr1InvalidatedRuns, Is.EqualTo(0));
            Assert.That(rep.Tcr1Summary.ValidRuns, Is.EqualTo(1));
        }

        // ========== 수정군 B: 유물 발동 기회 및 분모의 정확성 (B01~B08) ==========

        [Test]
        public void B01_B02_B03_B04_CrownShardOpportunityExcludesShield99CapAndCountsTriggerableStates()
        {
            OfficialBattleTelemetry RunEnemyAoeBattle(int initialPlayerShield, int aoeCount, bool ownCrownShard, int seed)
            {
                var battle = new BattleContext(seed) { DataVersion = "RD18-V1.0", Cards = _catalog.Cards, EnemyKits = new EnemyKitCatalog() };
                battle.Player = new RuntimePlayer("P", 80, new RuntimeDeck(Array.Empty<RuntimeCard>(), battle.Random));
                battle.EventSink = new RecordingBattleEventSink();
                if (ownCrownShard)
                {
                    battle.Relics.Add(RelicIds.BossCrownShard);
                    OfficialRelicEffects.Attach(battle);
                }
                var col = new OfficialBattleMeasurementCollector(_catalog, 0, 1, "TEST_B04", Array.Empty<string>(),
                    ownCrownShard ? new[] { RelicIds.BossCrownShard } : Array.Empty<string>(), battle);
                battle.MeasurementObserver = col;
                var enemy = new RuntimeEnemy("E1", "K1", 30, 3, 0, false);
                battle.Field.PlaceEnemy(enemy, SlotPosition.Front, battle);

                if (initialPlayerShield > 0)
                {
                    battle.ExecuteJudgment(new JudgmentInputRecord("SetupShield"), c =>
                    {
                        c.RunWithOrigin(new StatusOrigin { Source = BattleEventSource.Skill },
                            new BattleMeasurementSource(BattleMeasurementSourceKind.SkillCard, "RD15_C_COM_SS02"),
                            () => c.Player.Statuses.Apply(StatusType.Shield, initialPlayerShield, c));
                    });
                }

                for (int i = 0; i < aoeCount; i++)
                {
                    battle.ExecuteJudgment(new JudgmentInputRecord("EnemyAoE_" + i), c =>
                    {
                        OfficialRelicEffects.BeforeAreaDamage(c);
                        c.Queue.EnqueueMain(new DamageAction { Source = enemy, Target = c.Player, BaseDamage = 3, IsArea = true, EventSource = BattleEventSource.EnemyAction });
                        c.Queue.Process();
                    });
                }
                return col.FinalizeBattle(battle, new OfficialSimBattleRecord { EncounterId = "TEST_B04", Kind = NodeKind.Battle, CoreOutcome = BattleOutcome.Victory }, "NEC", seed);
            }

            // B01: Shield 99 상태에서 적 광역 피해 -> 실제 Shield 증가량 0이므로 발동 불가, 분모(발동 기회)에도 포함되면 안 됨
            var tel99 = RunEnemyAoeBattle(initialPlayerShield: StatusContainer.MaxShield, aoeCount: 1, ownCrownShard: true, seed: 101);
            Assert.That(tel99.RelicTriggerCounts.TryGetValue(RelicIds.BossCrownShard, out int t99) ? t99 : 0, Is.EqualTo(0));
            Assert.That(tel99.RelicOpportunityIds, Does.Not.Contain(RelicIds.BossCrownShard),
                "B01: Shield 99 상한으로 효과 적용량이 0인 적 광역 피해는 왕관 파편 발동 기회가 아니다");

            // §10.2: 발동 불가능한 Shield 99 전투만 있을 때 BuildRelicStats 분모는 0, TriggerRate는 null이어야 한다
            var simRes = new OfficialSimResult { ClassId = "NEC", Outcome = OfficialSimOutcome.Victory };
            simRes.FinalRelicIds.Add(RelicIds.BossCrownShard);
            var rec99 = new Engine.ProcessedRunRecord
            {
                Input = new OfficialValidatedRunInput(simRes, (OfficialSimRequest)null, null, _catalog,
                    telemetry: new OfficialRunTelemetry(new[] { tel99 }, null, null, startingRelicIds: new[] { RelicIds.BossCrownShard })),
                Validation = new OfficialConsumerValidationReport(true, null, null, OfficialSimUsageKind.FullRun, true, true, true, false, null)
            };
            var b04Stat = Engine.BuildRelicStats(new[] { rec99 }, new[] { rec99 }, _catalog).Single(r => r.RelicId == RelicIds.BossCrownShard);
            Assert.That(b04Stat.OpportunityBattles, Is.EqualTo(0));
            Assert.That(b04Stat.UntriggerableBattles, Is.EqualTo(1));
            Assert.That(b04Stat.TriggerRate, Is.Null);

            // B02: Shield 98 상태 -> +1 적용 가능 -> 발동 1회 + 기회 포함
            var tel98 = RunEnemyAoeBattle(initialPlayerShield: 98, aoeCount: 1, ownCrownShard: true, seed: 102);
            Assert.That(tel98.RelicTriggerCounts[RelicIds.BossCrownShard], Is.EqualTo(1));
            Assert.That(tel98.RelicOpportunityIds, Contains.Item(RelicIds.BossCrownShard));

            // B03 & B04: Shield 0 상태 2회 광역 -> 1회 발동 한도 소진, 2번째 광역에서 추가 발동 없음, 전투 기회는 1전투 유지
            var tel0 = RunEnemyAoeBattle(initialPlayerShield: 0, aoeCount: 2, ownCrownShard: true, seed: 103);
            Assert.That(tel0.RelicTriggerCounts[RelicIds.BossCrownShard], Is.EqualTo(1));
            Assert.That(tel0.RelicOpportunityIds, Contains.Item(RelicIds.BossCrownShard));
        }

        [Test]
        public void B05_B06_B07_SharedRootCauseRelicsIronShardScriptureAndPlayerDeathBoundaries()
        {
            // B06: N05 철 파편 Shield 경계 (95+4=99 -> delta 0 미적격, 94+4=98 -> +1 적격 발동)
            OfficialBattleTelemetry RunIronShard(int preShield, int seed)
            {
                var battle = new BattleContext(seed) { DataVersion = "RD18-V1.0", Cards = _catalog.Cards, EnemyKits = new EnemyKitCatalog() };
                battle.Player = new RuntimePlayer("P", 80, new RuntimeDeck(Array.Empty<RuntimeCard>(), battle.Random));
                battle.EventSink = new RecordingBattleEventSink();
                battle.Relics.Add(RelicIds.NormalIronShard);
                OfficialRelicEffects.Attach(battle);
                var col = new OfficialBattleMeasurementCollector(_catalog, 0, 1, "TEST_N05", Array.Empty<string>(), new[] { RelicIds.NormalIronShard }, battle);
                battle.MeasurementObserver = col;
                var ally = new RuntimeMonster("A1", "RD15_C_NEC_SM01", 20, 2, 0, null, false);
                battle.Field.TrySummonAlly(ally, SlotPosition.Front, battle);
                var enemy = new RuntimeEnemy("E1", "K1", 20, 2, 0, false);
                battle.Field.PlaceEnemy(enemy, SlotPosition.Front, battle);

                if (preShield > 0)
                {
                    battle.ExecuteJudgment(new JudgmentInputRecord("SetupPreShield"), c =>
                    {
                        c.RunWithOrigin(new StatusOrigin { Source = BattleEventSource.System },
                            new BattleMeasurementSource(BattleMeasurementSourceKind.Relic, RelicIds.NormalBoneCharm),
                            () => ally.Statuses.Apply(StatusType.Shield, preShield, c));
                    });
                }

                battle.ExecuteJudgment(new JudgmentInputRecord("CardShield"), c =>
                {
                    c.RunWithOrigin(new StatusOrigin { Source = BattleEventSource.Skill, CardInstanceId = 1 },
                        new BattleMeasurementSource(BattleMeasurementSourceKind.SkillCard, "RD15_C_COM_SS02"),
                        () =>
                        {
                            ally.Statuses.Apply(StatusType.Shield, 4, c);
                            OfficialRelicEffects.NoteShieldGrant(c, ally);
                            OfficialRelicEffects.FlushShieldGrants(c);
                        });
                });
                return col.FinalizeBattle(battle, new OfficialSimBattleRecord { EncounterId = "TEST_N05", Kind = NodeKind.Battle, CoreOutcome = BattleOutcome.Victory }, "NEC", seed);
            }

            var n05Capped = RunIronShard(95, 110);
            Assert.That(n05Capped.RelicTriggerCounts.TryGetValue(RelicIds.NormalIronShard, out int nt1) ? nt1 : 0, Is.EqualTo(0));
            Assert.That(n05Capped.RelicOpportunityIds, Does.Not.Contain(RelicIds.NormalIronShard), "95+4=99 도달 시 N05 추가 Shield는 0이므로 발동 기회가 아니다");

            var n05Eligible = RunIronShard(94, 111);
            Assert.That(n05Eligible.RelicTriggerCounts[RelicIds.NormalIronShard], Is.EqualTo(1));
            Assert.That(n05Eligible.RelicOpportunityIds, Contains.Item(RelicIds.NormalIronShard));

            // B05/B07-1: S04 구원의 성서 — 생존 적격 아군이 모두 만피 + Shield 99이면 회복/보호막 적용량 0 -> 발동 기회 제외
            var battleS04 = new BattleContext(112) { DataVersion = "RD18-V1.0", Cards = _catalog.Cards, EnemyKits = new EnemyKitCatalog() };
            battleS04.Player = new RuntimePlayer("P", 80, new RuntimeDeck(Array.Empty<RuntimeCard>(), battleS04.Random));
            battleS04.EventSink = new RecordingBattleEventSink();
            battleS04.Relics.Add(RelicIds.StarterScripture);
            OfficialRelicEffects.Attach(battleS04);
            var colS04 = new OfficialBattleMeasurementCollector(_catalog, 0, 1, "TEST_S04", Array.Empty<string>(), new[] { RelicIds.StarterScripture }, battleS04);
            battleS04.MeasurementObserver = colS04;
            var allyS04 = new RuntimeMonster("A1", "RD15_C_HOL_SM01", 10, 2, 0, null, false);
            battleS04.Field.TrySummonAlly(allyS04, SlotPosition.Front, battleS04);
            var enemyS04 = new RuntimeEnemy("E1", "K1", 20, 2, 0, false);
            battleS04.Field.PlaceEnemy(enemyS04, SlotPosition.Front, battleS04);

            battleS04.ExecuteJudgment(new JudgmentInputRecord("S04ZeroDelta"), c =>
            {
                // 1 피해 후 Shield 99 설정, 그리고 1 회복으로 만피+Shield 99 도달 -> 이후 S04 Flush는 추가 회복 0 + 추가 Shield 0
                c.Queue.EnqueueMain(new DamageAction { Source = enemyS04, Target = allyS04, BaseDamage = 1, EventSource = BattleEventSource.EnemyAction });
                c.Queue.Process();
                c.RunWithOrigin(new StatusOrigin { Source = BattleEventSource.System },
                    new BattleMeasurementSource(BattleMeasurementSourceKind.Relic, RelicIds.NormalBoneCharm),
                    () => allyS04.Statuses.Apply(StatusType.Shield, StatusContainer.MaxShield, c));
                c.CurrentMeasurementSource = new BattleMeasurementSource(BattleMeasurementSourceKind.SkillCard, "RD15_C_HOL_SS01");
                c.Heal(allyS04, 1, "TestHeal");
                OfficialRelicEffects.NoteAllyHeal(c, allyS04);
                OfficialRelicEffects.FlushAllyHeals(c);
            });
            var telS04 = colS04.FinalizeBattle(battleS04, new OfficialSimBattleRecord { EncounterId = "TEST_S04", Kind = NodeKind.Battle, CoreOutcome = BattleOutcome.Victory }, "HOL", 112);
            Assert.That(telS04.RelicTriggerCounts.TryGetValue(RelicIds.StarterScripture, out int st4) ? st4 : 0, Is.EqualTo(0));
            Assert.That(telS04.RelicOpportunityIds, Does.Not.Contain(RelicIds.StarterScripture),
                "B07: 만피+Shield 99 상태로 S04 실제 적용량이 0이면 발동 기회로 집계되면 안 된다");

            // B07-2: 플레이어 사망은 아군 몬스터 사망 유물(S01/N07) 발동 기회가 아니다
            var battlePDeath = new BattleContext(113) { DataVersion = "RD18-V1.0", Cards = _catalog.Cards, EnemyKits = new EnemyKitCatalog() };
            var deckCards = new[] { new RuntimeCard(1, "RD15_C_NEC_SM01", 1) };
            battlePDeath.Player = new RuntimePlayer("P", 5, new RuntimeDeck(deckCards, battlePDeath.Random));
            battlePDeath.EventSink = new RecordingBattleEventSink();
            var colPD = new OfficialBattleMeasurementCollector(_catalog, 0, 1, "TEST_PD", Array.Empty<string>(),
                new[] { RelicIds.StarterCrown, RelicIds.NormalAshPouch }, battlePDeath);
            battlePDeath.MeasurementObserver = colPD;
            var killer = new RuntimeEnemy("E1", "K1", 20, 10, 0, false);
            battlePDeath.Field.PlaceEnemy(killer, SlotPosition.Front, battlePDeath);
            battlePDeath.ExecuteJudgment(new JudgmentInputRecord("PlayerDies"), c =>
            {
                c.Queue.EnqueueMain(new DamageAction { Source = killer, Target = c.Player, BaseDamage = 10, EventSource = BattleEventSource.EnemyAction });
                c.Queue.Process();
            });
            var telPD = colPD.FinalizeBattle(battlePDeath, new OfficialSimBattleRecord { EncounterId = "TEST_PD", Kind = NodeKind.Battle, CoreOutcome = BattleOutcome.Defeat }, "NEC", 113);
            Assert.That(telPD.RelicOpportunityIds, Does.Not.Contain(RelicIds.StarterCrown), "플레이어 사망은 S01 발동 기회가 아니다");
            Assert.That(telPD.RelicOpportunityIds, Does.Not.Contain(RelicIds.NormalAshPouch), "플레이어 사망은 N07 발동 기회가 아니다");
        }

        // ========== 수정군 C: DL-HBE 실행 상태 및 평가 경계 (C01~C12) ==========

        [Test]
        public void C03_C04_C08_C10_C11_TechnicalSafetyCapsAndMissingBoundaryAreInvalidAndExcludedFromParetoAndSynergy()
        {
            var tempo = OfficialStrategyPolicies.CreateTempo(_catalog);

            // C03: 평가 경계(h=5) 이전 행동 수 안전 상한(MaxActionsPerTurnSafetyLimit=1) 중단 -> Ongoing이 아니라 Invalid
            var resActionCap = _sim.RunBattleWithTelemetry(new OfficialBattleSimRequest
            {
                ClassId = "NEC",
                EncounterId = "ENC.F1.B1",
                RunSeed = 2026L,
                BattleSeed = 2026,
                MaxBattleTurnsSafetyLimit = 5,
                MaxActionsPerTurnSafetyLimit = 1
            }, tempo, out var telActionCap);
            Assert.That(resActionCap.Outcome, Is.EqualTo(OfficialSimOutcome.Unfinished));
            Assert.That(resActionCap.Termination.CapKind, Is.EqualTo(OfficialSafetyCapKind.ActionsPerTurn));

            var snapActionCap = DlHbeEvaluator.ExtractCombatHorizonSnapshot(5, resActionCap, telActionCap.Battles[0], isFrozenCandidate: false);
            Assert.That(snapActionCap.IsValidEvaluation, Is.False, "C03: 행동 수 안전 상한 중단은 정상 평가로 취급되면 안 된다");
            Assert.That(snapActionCap.Performance.Res, Is.EqualTo(DlHbeOutcomeRank.Invalid));
            Assert.That(snapActionCap.ExecutionStatus, Is.Not.EqualTo(DlHbeHorizonExecutionStatus.Normal));
            Assert.That(snapActionCap.ErrorDetail, Does.Contain("ActionsPerTurn"));

            // C04: 평가 경계 이전 자동 공격 안전 상한(AutoAttackStepLimit=1) 중단 -> Ongoing이 아니라 Invalid
            var simLowAuto = new OfficialCoreSimulator(_catalog) { AutoAttackStepLimit = 1 };
            var resAutoCap = simLowAuto.RunBattleWithTelemetry(new OfficialBattleSimRequest
            {
                ClassId = "NEC",
                EncounterId = "ENC.F1.B1",
                RunSeed = 2026L,
                BattleSeed = 2026,
                MaxBattleTurnsSafetyLimit = 5,
                MaxActionsPerTurnSafetyLimit = 100
            }, new AutoAttackAllTestPolicy(), out var telAutoCap);
            Assert.That(resAutoCap.Outcome, Is.EqualTo(OfficialSimOutcome.Unfinished));
            Assert.That(resAutoCap.Termination.CapKind, Is.EqualTo(OfficialSafetyCapKind.AutoAttackSteps));

            var snapAutoCap = DlHbeEvaluator.ExtractCombatHorizonSnapshot(5, resAutoCap, telAutoCap.Battles[0], isFrozenCandidate: false);
            Assert.That(snapAutoCap.IsValidEvaluation, Is.False, "C04: 자동 공격 안전 상한 중단은 정상 평가로 취급되면 안 된다");
            Assert.That(snapAutoCap.Performance.Res, Is.EqualTo(DlHbeOutcomeRank.Invalid));
            Assert.That(snapAutoCap.ExecutionStatus, Is.EqualTo(DlHbeHorizonExecutionStatus.TechnicalSafetyCapAbort));
            Assert.That(snapAutoCap.ErrorDetail, Does.Contain("AutoAttackSteps"));

            // C08: BattleTurn 한도 종료라도 정확한 h라운드 종료 관측(LastRoundEnd.Round == h)이 없으면 Invalid
            var resH3 = _sim.RunBattleWithTelemetry(new OfficialBattleSimRequest
            {
                ClassId = "NEC",
                EncounterId = "ENC.F1.B1",
                RunSeed = 2026L,
                BattleSeed = 2026,
                MaxBattleTurnsSafetyLimit = 3,
                MaxActionsPerTurnSafetyLimit = 100
            }, tempo, out var telH3);
            Assert.That(resH3.Outcome, Is.EqualTo(OfficialSimOutcome.Unfinished));
            telH3.Battles[0].LastRoundEnd = null;
            var snapNoBoundary = DlHbeEvaluator.ExtractCombatHorizonSnapshot(3, resH3, telH3.Battles[0], isFrozenCandidate: false);
            Assert.That(snapNoBoundary.IsValidEvaluation, Is.False, "C08: 정확한 h라운드 경계 관측 부재 시 정상 Ongoing을 생성하면 안 된다");
            Assert.That(snapNoBoundary.Performance.Res, Is.EqualTo(DlHbeOutcomeRank.Invalid));

            // C10 & C11 + §10.3: 기술적 중단 후보가 Pareto 및 시너지 계산에 정상 성과로 포함되지 않음
            var abortCandidate = new DlHbeBudgetCandidate(
                "aborted_action_cap", 5, isLegalPath: true, containsTargetCard: true,
                snapActionCap.Performance, snapActionCap.Resource, snapActionCap.Auxiliary,
                initialStateHash: resActionCap.Battles[0].InitialBattleSnapshot?.SummaryHash ?? "H");
            var frontier = DlHbeEvaluator.ComputeParetoFrontier(3, 5, new[] { abortCandidate }, isExhaustiveOverAllLegalPaths: false);
            Assert.That(frontier.Nondominated.Count, Is.EqualTo(0), "C10: 무효 후보는 Pareto 전선에 포함되면 안 된다");
            Assert.That(frontier.ExcludedOverBudgetOrIllegalCount, Is.EqualTo(1));

            var okCandidate = new DlHbeBudgetCandidate("ok", 5, true, false,
                new DlHbePerformanceVector(DlHbeOutcomeRank.Ongoing, 5, 0, 5, 1, 80),
                new DlHbeResourceVector(1, 1), initialStateHash: abortCandidate.InitialStateHash);
            var syn = DlHbeEvaluator.EvaluateHSynergy01("A", "B", 5, 3, okCandidate, okCandidate, okCandidate, abortCandidate);
            Assert.That(syn.IsDefined, Is.False, "C11: 무효 후보는 시너지 계산을 생성하면 안 된다");
        }

        [Test]
        public void C01_C02_C05_C06_C07_C09_EvaluateHCombat01NormalHorizonsEarlyExitAndErrorNonCloning()
        {
            var tempo = OfficialStrategyPolicies.CreateTempo(_catalog);

            // C01/C02/C05: 정상 1·3·5·10 평가 및 정상 조기 승리 동결
            var c01Win = DlHbeEvaluator.EvaluateHCombat01(_sim, "NEC", "ENC.F1.N1", tempo, 2026L, 2026);
            Assert.That(c01Win.AllHorizonsValid, Is.True);
            Assert.That(c01Win.Horizons.Select(h => h.Horizon), Is.EqualTo(new[] { 1, 3, 5, 10 }));
            Assert.That(c01Win.Horizons.All(h => h.ExecutionStatus == DlHbeHorizonExecutionStatus.Normal), Is.True);

            // C06: 정상 조기 패배(1턴 포기) -> 모든 경계 Loss + Normal 유지
            var c01Loss = DlHbeEvaluator.EvaluateHCombat01(_sim, "NEC", "ENC.F1.N1", new ForfeitTurn1Policy(), 2026L, 2026);
            Assert.That(c01Loss.AllHorizonsValid, Is.True);
            Assert.That(c01Loss.Horizons.All(h => h.Performance.Res == DlHbeOutcomeRank.Loss && h.ExecutionStatus == DlHbeHorizonExecutionStatus.Normal), Is.True);
            Assert.That(c01Loss.Horizons.Skip(1).All(h => h.FrozenFromEarlyExit), Is.True);

            // C03 + C09: EvaluateHCombat01 직접 경계에서 행동 수 상한 중단 시 전 경계 Invalid, frozenFromEarlyExit=false
            var c01CapAbort = DlHbeEvaluator.EvaluateHCombat01(_sim, "NEC", "ENC.F1.B1", tempo, 2026L, 2026, maxActionsPerTurnSafetyLimit: 1);
            Assert.That(c01CapAbort.AllHorizonsValid, Is.False);
            Assert.That(c01CapAbort.Horizons.All(h =>
                h.ExecutionStatus == DlHbeHorizonExecutionStatus.TechnicalSafetyCapAbort
                && h.Performance.Res == DlHbeOutcomeRank.Invalid
                && !h.FrozenFromEarlyExit
                && !h.IsValidEvaluation), Is.True);

            // C07 + C09: 불법 명령 오류 상태는 후속 경계에 정상 조기 종료로 복제되지 않음
            var c01Illegal = DlHbeEvaluator.EvaluateHCombat01(_sim, "NEC", "ENC.F1.N1", new IllegalCommandPolicy(), 2026L, 2026);
            Assert.That(c01Illegal.AllHorizonsValid, Is.False);
            Assert.That(c01Illegal.Horizons.All(h =>
                h.ExecutionStatus == DlHbeHorizonExecutionStatus.IllegalCommand
                && h.Performance.Res == DlHbeOutcomeRank.Invalid
                && !h.FrozenFromEarlyExit), Is.True);
        }

        // ========== 수정군 D: 결정적 JSON 및 공식 평가 출력 (D01~D10) ==========

        [Test]
        public void D01_D02_D03_D04_D05_CrnRecomputationUnderPermutedMixedInputsProducesByteIdenticalJson()
        {
            var policy = OfficialStrategyPolicies.CreateTempo(_catalog);
            var req1 = new OfficialSimRequest { ClassId = "NEC", Seed = 2026L, Scope = OfficialSimScope.SingleBattle, MaxFloor = 1 };
            var req2 = new OfficialSimRequest { ClassId = "BEA", Seed = 2027L, Scope = OfficialSimScope.SingleBattle, MaxFloor = 1 };
            var req3 = new OfficialSimRequest { ClassId = "ELE", Seed = 2028L, Scope = OfficialSimScope.SingleBattle, MaxFloor = 1 };
            var req4 = new OfficialSimRequest { ClassId = "HOL", Seed = 2029L, Scope = OfficialSimScope.SingleBattle, MaxFloor = 1 };

            var r1 = _sim.RunWithTelemetry(req1, policy, out var t1);
            var r2 = _sim.RunWithTelemetry(req2, policy, out var t2);
            var r3 = _sim.RunWithTelemetry(req3, policy, out var t3);
            var r4 = _sim.RunWithTelemetry(req4, policy, out var t4);

            var valid1 = new OfficialValidatedRunInput(r1, req1, policy, _catalog, OfficialSeedSetKind.Explore, telemetry: t1);
            var valid2 = new OfficialValidatedRunInput(r2, req2, policy, _catalog, OfficialSeedSetKind.Explore, telemetry: t2);
            var dup3a = new OfficialValidatedRunInput(r3, req3, policy, _catalog, OfficialSeedSetKind.Explore, telemetry: t3);
            var dup3b = new OfficialValidatedRunInput(r3, req3, policy, _catalog, OfficialSeedSetKind.Explore, telemetry: t3);
            var dup4a = new OfficialValidatedRunInput(r4, req4, policy, _catalog, OfficialSeedSetKind.Explore, telemetry: t4);
            var dup4b = new OfficialValidatedRunInput(r4, req4, policy, _catalog, OfficialSeedSetKind.Explore, telemetry: t4);
            // 서로 다른 원인으로 부적격인 입력 2건 (원본 요청 누락 vs TCR-1 텔레메트리 누락)
            var badMissingReq = new OfficialValidatedRunInput(r1, (OfficialSimRequest)null, policy, _catalog, OfficialSeedSetKind.Explore, telemetry: t1);
            var badNoTel = new OfficialValidatedRunInput(r2, req2, policy, _catalog, OfficialSeedSetKind.Explore, telemetry: null);

            // 순서 A vs 순서 B: CRN을 재사용하지 않고 순서만 바꿔 처음부터 재계산
            var groupA_Order1 = new[] { valid1, dup3a, badMissingReq, valid2, dup3b, dup4a, badNoTel, dup4b };
            var groupA_Order2 = new[] { badNoTel, dup4b, valid2, dup4a, badMissingReq, dup3b, valid1, dup3a };
            var groupB_Order1 = new[] { valid1, valid2, dup3a, dup3b, badNoTel };
            var groupB_Order2 = new[] { badNoTel, dup3b, valid2, dup3a, valid1 };

            var crn1 = Engine.CompareCrnInputs("FinalHp", "ScopedRun", "A", "B", "mixed permutation", groupA_Order1, groupB_Order1, (i, v) => i.Result.FinalHp);
            var crn2 = Engine.CompareCrnInputs("FinalHp", "ScopedRun", "A", "B", "mixed permutation", groupA_Order2, groupB_Order2, (i, v) => i.Result.FinalHp);

            Assert.That(crn1.ValidPairCount, Is.EqualTo(2));
            Assert.That(crn2.ValidPairCount, Is.EqualTo(2));
            Assert.That(crn1.DuplicatePairCount, Is.EqualTo(crn2.DuplicatePairCount));
            Assert.That(crn1.IneligibleResultCount, Is.EqualTo(crn2.IneligibleResultCount));
            Assert.That(crn1.Diagnostics, Is.EqualTo(crn2.Diagnostics),
                "D01~D04: 정상·중복·부적격 혼합 입력의 순서를 바꿔 CRN을 재계산해도 진단 순서까지 완전히 결정적이어야 한다");

            var rep1 = Engine.Evaluate(new OfficialStatisticsEvaluationRequest
            {
                RequestId = "exec05-d05",
                Catalog = _catalog,
                Inputs = new[] { valid1, valid2 },
                CrnComparisons = new[] { crn1 }
            });
            var rep2 = Engine.Evaluate(new OfficialStatisticsEvaluationRequest
            {
                RequestId = "exec05-d05",
                Catalog = _catalog,
                Inputs = new[] { valid2, valid1 },
                CrnComparisons = new[] { crn2 }
            });

            string json1 = Engine.ToCanonicalJson(rep1);
            string json2 = Engine.ToCanonicalJson(rep2);
            Assert.That(Sha256Hex(json1), Is.EqualTo(Sha256Hex(json2)), "D05: 동일 의미 입력의 재계산 정규 JSON SHA-256이 완전 일치해야 한다");

            // D06: 실제 의미가 다른 통계 입력(서로 다른 런 집합)은 서로 다른 정규 JSON을 생성해야 한다
            var repDiff = Engine.Evaluate(new OfficialStatisticsEvaluationRequest
            {
                RequestId = "exec05-d05",
                Catalog = _catalog,
                Inputs = new[] { valid1 },
                CrnComparisons = new[] { crn1 }
            });
            Assert.That(Sha256Hex(Engine.ToCanonicalJson(repDiff)), Is.Not.EqualTo(Sha256Hex(json1)),
                "D06: 실제 의미가 다른 공식 통계 입력은 출력 차이를 보존해야 한다");
        }

        [Test]
        public void Integration_10_4_AllFourClassesRealCoreRunsPassFullStatsCrnAndDeterministicJsonPipeline()
        {
            var plan = OfficialSeedPlan.CreateGrid("exec05-4cls", new[] { "BEA", "ELE", "HOL", "NEC" },
                new[] { OfficialStrategyPolicyIds.Tempo }, new[] { 2026L },
                OfficialSimScope.UpToFloor, 2, OfficialSeedSetKind.TestOnly, isOfficialSeedSet: false);
            var runs = OfficialStatisticsRunner.ExecuteSeedPlan(plan, _sim);
            var crnForward = Engine.CompareCrnInputs("FinalHp", "ScopedRun", "T1", "T2", "identity", runs, runs, (i, v) => i.Result.FinalHp);
            var crnReverse = Engine.CompareCrnInputs("FinalHp", "ScopedRun", "T1", "T2", "identity", runs.Reverse(), runs.Reverse(), (i, v) => i.Result.FinalHp);

            var repForward = Engine.Evaluate(new OfficialStatisticsEvaluationRequest
            {
                RequestId = "exec05-10-4",
                Catalog = _catalog,
                SeedPlan = plan,
                Inputs = runs,
                CrnComparisons = new[] { crnForward }
            });
            var repReverse = Engine.Evaluate(new OfficialStatisticsEvaluationRequest
            {
                RequestId = "exec05-10-4",
                Catalog = _catalog,
                SeedPlan = plan,
                Inputs = runs.Reverse().ToArray(),
                CrnComparisons = new[] { crnReverse }
            });

            Assert.That(repForward.Population.IsMeasurementValid, Is.True, string.Join(";", repForward.Population.MeasurementInvalidationReasons));
            Assert.That(repForward.Population.ValidResults, Is.EqualTo(4));
            Assert.That(repForward.Population.Tcr1InvalidatedRuns, Is.EqualTo(0));
            Assert.That(repForward.Tcr1Summary.ValidRuns, Is.EqualTo(4));
            Assert.That(crnForward.ValidPairCount, Is.EqualTo(4));
            Assert.That(Sha256Hex(Engine.ToCanonicalJson(repForward)), Is.EqualTo(Sha256Hex(Engine.ToCanonicalJson(repReverse))));
        }

        [Test]
        public void D07_D08_D09_DlHbeCanonicalJsonIncludesHCombat01ExecutionStatusErrorAndAuxiliaryVector()
        {
            // D07 & D09: 정상 H-COMBAT-01 출력에 실행 상태·적격 여부·오류 사유·보조 벡터(cEx, lRm, sR, sB, rEnd) 포함
            var normalReport = DlHbeEvaluator.EvaluateAllStaticGates(_catalog, _sim);
            string normalJson = DlHbeEvaluator.ToCanonicalJson(normalReport);
            using (var doc = JsonDocument.Parse(normalJson))
            {
                var c01 = doc.RootElement.GetProperty("formulas").GetProperty("H-COMBAT-01");
                Assert.That(c01.GetProperty("allHorizonsValid").GetBoolean(), Is.True);
                var h0 = c01.GetProperty("horizons")[0];
                Assert.That(h0.GetProperty("executionStatus").GetString(), Is.EqualTo("Normal"));
                Assert.That(h0.GetProperty("isValidEvaluation").GetBoolean(), Is.True);
                Assert.That(h0.TryGetProperty("errorDetail", out _), Is.True);
                Assert.That(h0.TryGetProperty("cEx", out _), Is.True);
                Assert.That(h0.TryGetProperty("lRm", out _), Is.True);
                Assert.That(h0.TryGetProperty("sR", out _), Is.True);
                Assert.That(h0.TryGetProperty("sB", out _), Is.True);
                Assert.That(h0.TryGetProperty("rEnd", out _), Is.True);
            }

            // D08: 오류 H-COMBAT-01 출력에 비정상 실행 상태·오류 사유가 보존되고 formulaStatuses도 measured=false로 구분됨
            var errCombat = DlHbeEvaluator.EvaluateHCombat01(_sim, "NEC", "ENC.F1.N1", new IllegalCommandPolicy(), 2026L, 2026);
            var errReport = new DlHbeFullEvaluationReport(
                normalReport.ContentFingerprint, normalReport.FormulaCatalog, normalReport.Gates,
                normalReport.HStat01, normalReport.HStat02, errCombat, normalReport.HEffect01, normalReport.HClass01,
                normalReport.HEnemy01, normalReport.HBoss01, normalReport.HEncounter01,
                normalReport.HBudget01, normalReport.HSynergy01, normalReport.HSynergy02,
                normalReport.HRelic01, normalReport.HBuff01, normalReport.HCurse01, normalReport.HFloor01, normalReport.HEcon01, normalReport.HRun01);
            string errJson = DlHbeEvaluator.ToCanonicalJson(errReport);
            using (var doc = JsonDocument.Parse(errJson))
            {
                var c01 = doc.RootElement.GetProperty("formulas").GetProperty("H-COMBAT-01");
                Assert.That(c01.GetProperty("allHorizonsValid").GetBoolean(), Is.False);
                var h0 = c01.GetProperty("horizons")[0];
                Assert.That(h0.GetProperty("executionStatus").GetString(), Is.EqualTo("IllegalCommand"));
                Assert.That(h0.GetProperty("isValidEvaluation").GetBoolean(), Is.False);
                Assert.That(h0.GetProperty("res").GetString(), Is.EqualTo("Invalid"));
                Assert.That(h0.GetProperty("errorDetail").GetString(), Is.Not.Empty);

                var statusC01 = doc.RootElement.GetProperty("formulaStatuses").EnumerateArray()
                    .Single(e => e.GetProperty("formulaId").GetString() == "H-COMBAT-01");
                Assert.That(statusC01.GetProperty("measured").GetBoolean(), Is.False);
                Assert.That(statusC01.GetProperty("eligibleItemCount").GetInt32(), Is.EqualTo(0));
            }
        }

        private static string Sha256Hex(string text)
        {
            using var sha = SHA256.Create();
            return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(text))).Replace("-", "");
        }

        private sealed class IllegalCommandPolicy : IOfficialSimulationPolicy
        {
            public string PolicyId => "exec05-illegal-policy";
            public string PolicyVersion => "1.0";
            public void BeginRun(OfficialSimRunContext context) { }
            public void BeginBattle(OfficialSimBattleContext context) { }
            public OfficialSimCommand SelectCommand(OfficialSimState state, IReadOnlyList<OfficialSimCommand> legalCommands) =>
                new OfficialSimCommand(OfficialSimCommandKind.PlayCard, "battle:play:999999", cardInstanceId: 999999, cardId: "NON_EXISTENT");
        }

        private sealed class AutoAttackAllTestPolicy : IOfficialSimulationPolicy
        {
            public string PolicyId => "exec05-autoattackall-policy";
            public string PolicyVersion => "1.0";
            public void BeginRun(OfficialSimRunContext context) { }
            public void BeginBattle(OfficialSimBattleContext context) { }
            public OfficialSimCommand SelectCommand(OfficialSimState state, IReadOnlyList<OfficialSimCommand> legalCommands)
            {
                var nonForfeit = legalCommands.Where(c => c.Kind != OfficialSimCommandKind.Forfeit).ToArray();
                int allies = state.Battle?.Allies.Count(a => a.Occupied) ?? 0;
                if (allies < 2)
                {
                    var summon = nonForfeit.FirstOrDefault(c => c.Kind == OfficialSimCommandKind.PlayCard && c.CardInputType == CardInputType.Summon);
                    if (summon != null) return summon;
                }
                var autoAll = nonForfeit.FirstOrDefault(c => c.Kind == OfficialSimCommandKind.AutoAttackAll);
                if (autoAll != null) return autoAll;
                return nonForfeit.FirstOrDefault(c => c.Kind == OfficialSimCommandKind.EndTurn) ?? nonForfeit[0];
            }
        }

        private sealed class ForfeitTurn1Policy : IOfficialSimulationPolicy
        {
            public string PolicyId => "exec05-forfeit-policy";
            public string PolicyVersion => "1.0";
            public void BeginRun(OfficialSimRunContext context) { }
            public void BeginBattle(OfficialSimBattleContext context) { }
            public OfficialSimCommand SelectCommand(OfficialSimState state, IReadOnlyList<OfficialSimCommand> legalCommands) =>
                legalCommands.FirstOrDefault(c => c.Kind == OfficialSimCommandKind.Forfeit) ?? legalCommands[0];
        }
    }
}
