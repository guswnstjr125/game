using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using DarkLegion.Core;
using DarkLegion.Sim;
using NUnit.Framework;
using Engine = DarkLegion.Sim.OfficialStatisticsEngine;

namespace DarkLegion.Core.Tests
{
    /// <summary>
    /// IMP-063 EXEC-04 PM-F01-R~09-R 잔여 결함 검출 반례 및 집중 회귀 시험 스위트.
    /// </summary>
    [TestFixture]
    [Category("IMP_063")]
    [Category("IMP_063_EXEC04")]
    public sealed class Imp063Exec04ResidualDefectTests
    {
        private const string BearTrap = "RD15_C_BEA_TR01";
        private const string BellTrap = "RD15_C_COM_TR03"; // BEA 시작 덱에 없는 공식 함정
        private OfficialProductCatalog _catalog;
        private OfficialCoreSimulator _sim;

        [OneTimeSetUp]
        public void OneTimeSetUp()
        {
            _catalog = DesignDataFiles.LoadOfficial();
            _sim = new OfficialCoreSimulator(_catalog);
        }

        // ---------- PM-F01-R (§6.3): RunStrategyContext 일치·변조·원천 ID 누락·정상 Other 원천·무효 분모 제외 ----------

        [Test]
        public void F01R_AcceptsMatchingRunStrategyContextAndRejectsCrossRunOrTamperedContext()
        {
            var policy = OfficialStrategyPolicies.CreateTempo(_catalog);
            var req1 = new OfficialSimRequest { ClassId = "NEC", Seed = 2026L, Scope = OfficialSimScope.SingleBattle, MaxFloor = 1 };
            var req2 = new OfficialSimRequest { ClassId = "BEA", Seed = 2027L, Scope = OfficialSimScope.UpToFloor, MaxFloor = 1 };
            var res1 = _sim.RunWithTelemetry(req1, policy, out var tel1);
            var res2 = _sim.RunWithTelemetry(req2, policy, out var tel2);

            // 1. 정상 일치 RunStrategyContext -> 통과, 유효 표본 1
            var validRep = Engine.Evaluate(new OfficialStatisticsEvaluationRequest
            {
                RequestId = "f01r-valid",
                Catalog = _catalog,
                Inputs = new[] { new OfficialValidatedRunInput(res1, req1, policy, _catalog, runStrategyContext: tel1.RunStrategyContext, telemetry: tel1) }
            });
            Assert.That(validRep.Population.IsMeasurementValid, Is.True);
            Assert.That(validRep.Population.ValidResults, Is.EqualTo(1));
            Assert.That(validRep.Tcr1Summary.ValidRuns, Is.EqualTo(1));

            // 2. 정상 전투 자료에 다른 런의 전략 정보를 연결 -> 무효, 유효 분모 제외
            var crossRun = new OfficialValidatedRunInput(res1, req1, policy, _catalog, runStrategyContext: tel2.RunStrategyContext, telemetry: tel1);
            var crossRep = Engine.Evaluate(new OfficialStatisticsEvaluationRequest
            {
                RequestId = "f01r-cross",
                Catalog = _catalog,
                Inputs = new[] { crossRun }
            });
            Assert.That(crossRep.Population.Tcr1InvalidatedRuns, Is.EqualTo(1));
            Assert.That(crossRep.Population.ValidResults, Is.EqualTo(0));
            Assert.That(crossRep.Population.IsMeasurementValid, Is.False);
            Assert.That(crossRep.Tcr1Summary.ValidRuns, Is.EqualTo(0));

            // 3. 전략 입력만 변조 + 정상 런 1건 혼합 -> 변조 런만 무효 분모 제외, 전체 측정 무효
            var forgedCtx = new Tcr1RunStrategyContext(
                newlyAcquiredMonsterCount: 99,
                newlyAcquiredDirectDamageSkillCount: 99,
                hasDisallowedSkillForPureTrap: true,
                endDeckMonsterCount: 0,
                endDeckTotalCount: 999,
                battleContexts: Array.Empty<Tcr1BattleStrategyContext>());
            var tampered = new OfficialValidatedRunInput(res1, req1, policy, _catalog, runStrategyContext: forgedCtx, telemetry: tel1);
            var mixedRep = Engine.Evaluate(new OfficialStatisticsEvaluationRequest
            {
                RequestId = "f01r-mixed",
                Catalog = _catalog,
                Inputs = new[]
                {
                    new OfficialValidatedRunInput(res2, req2, policy, _catalog, telemetry: tel2),
                    tampered
                }
            });
            Assert.That(mixedRep.Population.ValidResults, Is.EqualTo(1));
            Assert.That(mixedRep.Population.Tcr1InvalidatedRuns, Is.EqualTo(1));
            Assert.That(mixedRep.Tcr1Summary.ValidRuns, Is.EqualTo(1));
            Assert.That(mixedRep.Population.IsMeasurementValid, Is.False);
        }

        [Test]
        public void F01R_DetectsMissingRequiredSourceIdAndPreservesLegitimateRelicOtherSource()
        {
            // 1. SkillCard인데 필수 SourceId가 비어 있음 -> Kind 이름 대체 금지, 무효
            var battleBad = new BattleContext(93) { DataVersion = "RD18-V1.0", Cards = _catalog.Cards, EnemyKits = new EnemyKitCatalog() };
            battleBad.Player = new RuntimePlayer("P", 80, new RuntimeDeck(Array.Empty<RuntimeCard>(), battleBad.Random));
            battleBad.EventSink = new RecordingBattleEventSink();
            var colBad = new OfficialBattleMeasurementCollector(_catalog, 0, 1, "TEST", Array.Empty<string>(), Array.Empty<string>(), battleBad);
            battleBad.MeasurementObserver = colBad;
            var enemyBad = new RuntimeEnemy("E1", "K1", 10, 2, 0, false);
            battleBad.Field.PlaceEnemy(enemyBad, SlotPosition.Front, battleBad);

            battleBad.ExecuteJudgment(new JudgmentInputRecord("MissingIdTest"), c =>
            {
                c.CurrentMeasurementSource = new BattleMeasurementSource(BattleMeasurementSourceKind.SkillCard, "");
                c.Queue.EnqueueMain(new DamageAction { Source = c.Player, Target = enemyBad, BaseDamage = 4, EventSource = BattleEventSource.Skill });
                c.Queue.Process();
            });

            var telBad = colBad.FinalizeBattle(battleBad, new OfficialSimBattleRecord { EncounterId = "TEST", Kind = NodeKind.Battle, CoreOutcome = BattleOutcome.Victory }, "NEC", 1L);
            var evalBad = OfficialTcr1Engine.EvaluateBattle(telBad.Tcr1Input);
            Assert.That(telBad.Tcr1Input.HasMissingSource, Is.True);
            Assert.That(evalBad.IsValid, Is.False);

            // 2. 공식 허용 Other 원천(Relic + 유물 ID) -> 정상 Other 귀속 및 유효
            var battleOk = new BattleContext(93) { DataVersion = "RD18-V1.0", Cards = _catalog.Cards, EnemyKits = new EnemyKitCatalog() };
            battleOk.Player = new RuntimePlayer("P", 80, new RuntimeDeck(Array.Empty<RuntimeCard>(), battleOk.Random));
            battleOk.EventSink = new RecordingBattleEventSink();
            var colOk = new OfficialBattleMeasurementCollector(_catalog, 0, 1, "TEST", Array.Empty<string>(), new[] { RelicIds.NormalBoneCharm }, battleOk);
            battleOk.MeasurementObserver = colOk;
            var enemyOk = new RuntimeEnemy("E1", "K1", 10, 2, 0, false);
            battleOk.Field.PlaceEnemy(enemyOk, SlotPosition.Front, battleOk);

            battleOk.ExecuteJudgment(new JudgmentInputRecord("RelicOtherSource"), c =>
            {
                c.CurrentMeasurementSource = new BattleMeasurementSource(BattleMeasurementSourceKind.Relic, RelicIds.NormalBoneCharm);
                c.Queue.EnqueueMain(new DamageAction { Source = c.Player, Target = enemyOk, BaseDamage = 4, EventSource = BattleEventSource.System });
                c.Queue.Process();
            });

            var telOk = colOk.FinalizeBattle(battleOk, new OfficialSimBattleRecord { EncounterId = "TEST", Kind = NodeKind.Battle, CoreOutcome = BattleOutcome.Victory }, "NEC", 1L);
            var evalOk = OfficialTcr1Engine.EvaluateBattle(telOk.Tcr1Input);
            Assert.That(evalOk.IsValid, Is.True, string.Join(";", evalOk.Issues));
            Assert.That(evalOk.DamageByCategory[Tcr1Category.Other], Is.EqualTo(4));
        }

        // ---------- PM-F02-R (§7.3): 전체 92 / 이행 43 / 순수 49 분리 + 미성립/조건 변경 런 ----------

        [Test]
        public void F02R_SeparatesFullRun92Transition43PostFormationPure49AndHandlesUnformedOrBrokenRuns()
        {
            Tcr1BattleInput B(int i, int monsters, bool boss, int amount) => new Tcr1BattleInput(
                i, "E" + i, amount, 0,
                new[] { new Tcr1DamageRecord(Tcr1Category.Trap, amount, 0, BearTrap) },
                Array.Empty<Tcr1EnemyAttackRecord>(),
                strategyContext: new Tcr1BattleStrategyContext(i, i + 1, monsters, 3, 0, 0, pursuingPureTrap: true, pursuingPureMagic: false),
                isBossBattle: boss,
                battleWon: true);

            Tcr1RunEvaluation Pure(int formedAt) => OfficialTcr1Engine.EvaluateRun(
                Enumerable.Range(0, 4).Select(i => B(i, i < formedAt ? 2 : 0, i == 3, 10 + i)).ToArray(),
                new Tcr1RunStrategyContext(0, 0, false, 0, 10, null));

            // EXEC-03 지시 사례: Pure(1) [이행 10, 순수 11+12+13=36], Pure(3) [이행 10+11+12=33, 순수 13] -> 전체 92, 이행 43, 순수 49, 순수 보스 26
            Engine.ProcessedRunRecord MakeRun(Tcr1RunEvaluation tcr, bool won = false) => new Engine.ProcessedRunRecord
            {
                Input = new OfficialValidatedRunInput(new OfficialSimResult { ClassId = "BEA", Outcome = won ? OfficialSimOutcome.Victory : OfficialSimOutcome.Defeat },
                    (OfficialSimRequest)null, null, _catalog, telemetry: new OfficialRunTelemetry(Array.Empty<OfficialBattleTelemetry>(), null, null)),
                Validation = new OfficialConsumerValidationReport(true, null, null, OfficialSimUsageKind.FullRun, true, true, won, false, null),
                Tcr1 = tcr
            };

            var summary = Engine.BuildTcr1Summary(new List<Engine.ProcessedRunRecord> { MakeRun(Pure(1), won: true), MakeRun(Pure(3), won: false) });
            var pure = summary.Strategies.Single(x => x.Strategy == Tcr1StrategyClass.PureTrap);
            Assert.That(pure.FullRunContributionByCategory[Tcr1Category.Trap], Is.EqualTo(92), "전체 런 기여도 = 92");
            Assert.That(pure.ContributionByCategory[Tcr1Category.Trap], Is.EqualTo(92), "하위 호환 전체 기여도 보존");
            Assert.That(pure.TransitionContributionByCategory[Tcr1Category.Trap], Is.EqualTo(43), "이행 구간 기여도 = 10 + (10+11+12) = 43");
            Assert.That(pure.PostFormationPureContributionByCategory[Tcr1Category.Trap], Is.EqualTo(49), "순수 성립 이후 기여도 = (11+12+13) + 13 = 49");
            Assert.That(pure.PostFormationPureBossContributionByCategory[Tcr1Category.Trap], Is.EqualTo(26), "순수 성립 이후 보스전 기여도 = 13 + 13 = 26");
            Assert.That(pure.TransitionBattleCount, Is.EqualTo(4));
            Assert.That(pure.PostFormationPureBattleCount, Is.EqualTo(4));

            // 순수 구간이 없는 런 (전투 전체가 이행/일반) -> PureTrap 미성립, TrapFocused 분류, PostFormationPure=0
            var noPureRun = OfficialTcr1Engine.EvaluateRun(
                new[] { B(0, 2, false, 10), B(1, 1, true, 12) },
                new Tcr1RunStrategyContext(0, 0, false, 1, 10, null));
            Assert.That(noPureRun.StrategyClass, Is.EqualTo(Tcr1StrategyClass.TrapFocused));
            Assert.That(noPureRun.StrategyFormationBattleIndex, Is.Null);
            Assert.That(noPureRun.PostFormationPureContributionByCategory[Tcr1Category.Trap], Is.EqualTo(0));
            Assert.That(noPureRun.TransitionContributionByCategory[Tcr1Category.Trap], Is.EqualTo(22));

            // 중간에 순수 조건이 깨진 런 (0:순수, 1:몬스터 포함 이행 -> 끝까지 순수 유지 실패) -> PureTrap 미성립
            var brokenRun = OfficialTcr1Engine.EvaluateRun(
                new[] { B(0, 0, false, 15), B(1, 1, true, 10) },
                new Tcr1RunStrategyContext(0, 0, false, 1, 10, null));
            Assert.That(brokenRun.StrategyClass, Is.EqualTo(Tcr1StrategyClass.TrapFocused));
            Assert.That(brokenRun.StrategyFormationBattleIndex, Is.Null);
            Assert.That(brokenRun.PostFormationPureContributionByCategory[Tcr1Category.Trap], Is.EqualTo(0));
        }

        // ---------- PM-F03-R (§8.3): CRN 적격성 (TCR-1 무효, SeedSetKind 불일치, AutoAttackStepLimit 불일치, 정상/혼합) ----------

        [Test]
        public void F03R_CrnEnforcesTcr1ValiditySeedSetKindAutoAttackLimitAndMixedEligibility()
        {
            var policy = OfficialStrategyPolicies.CreateTempo(_catalog);
            var req1 = new OfficialSimRequest { ClassId = "NEC", Seed = 2026L, Scope = OfficialSimScope.SingleBattle, MaxFloor = 1 };
            var req2 = new OfficialSimRequest { ClassId = "NEC", Seed = 2027L, Scope = OfficialSimScope.SingleBattle, MaxFloor = 1 };
            var resA1 = _sim.RunWithTelemetry(req1, policy, out var telA1);
            var resB1 = _sim.RunWithTelemetry(req1, policy, out var telB1);
            var resA2 = _sim.RunWithTelemetry(req2, policy, out var telA2);
            var resB2 = _sim.RunWithTelemetry(req2, policy, out var telB2);

            var validA1 = new OfficialValidatedRunInput(resA1, req1, policy, _catalog, OfficialSeedSetKind.Explore, telemetry: telA1);
            var validB1 = new OfficialValidatedRunInput(resB1, req1, policy, _catalog, OfficialSeedSetKind.Explore, telemetry: telB1);
            var validA2 = new OfficialValidatedRunInput(resA2, req2, policy, _catalog, OfficialSeedSetKind.Explore, telemetry: telA2);
            var bareB1 = new OfficialValidatedRunInput(_sim.Run(req1, policy), req1, policy, _catalog, OfficialSeedSetKind.Explore);

            // 1. 한쪽 TCR-1 무효
            var crnTcr = Engine.CompareCrnInputs("FinalHp", "ScopedRun", "A", "B", "TCR invalid",
                new[] { validA1 }, new[] { bareB1 }, (i, v) => i.Result.FinalHp);
            Assert.That(crnTcr.ValidPairCount, Is.EqualTo(0));
            Assert.That(crnTcr.IneligibleResultCount, Is.EqualTo(1));
            Assert.That(crnTcr.Diagnostics, Has.Some.Contains("TCR1_INVALID"));

            // 2. 동일 숫자 시드지만 SeedSetKind 불일치 (Explore vs Holdout)
            var holdoutB1 = new OfficialValidatedRunInput(resB1, req1, policy, _catalog, OfficialSeedSetKind.Holdout, telemetry: telB1);
            var crnSeedSet = Engine.CompareCrnInputs("FinalHp", "ScopedRun", "A", "B", "SeedSetKind mismatch",
                new[] { validA1 }, new[] { holdoutB1 }, (i, v) => i.Result.FinalHp);
            Assert.That(crnSeedSet.ValidPairCount, Is.EqualTo(0));
            Assert.That(crnSeedSet.UncomparableSettingDriftCount, Is.EqualTo(1));
            Assert.That(crnSeedSet.Diagnostics, Has.Some.Contains("SEED_SET_KIND_MISMATCH"));

            // 3. AutoAttackStepLimit만 다른 경우 (양측 모두 개별 요청 검증은 통과하지만 CRN 설정 드리프트로 차단)
            var simDiffLimit = new OfficialCoreSimulator(_catalog) { AutoAttackStepLimit = 500 };
            var resDiff = simDiffLimit.RunWithTelemetry(req1, policy, out var telDiff);
            var diffB1 = new OfficialValidatedRunInput(resDiff, req1, policy, _catalog, OfficialSeedSetKind.Explore, telemetry: telDiff, expectedAutoAttackStepLimit: 500);
            var crnAuto = Engine.CompareCrnInputs("FinalHp", "ScopedRun", "A", "B", "AutoAttackStepLimit mismatch",
                new[] { validA1 }, new[] { diffB1 }, (i, v) => i.Result.FinalHp);
            Assert.That(crnAuto.ValidPairCount, Is.EqualTo(0));
            Assert.That(crnAuto.UncomparableSettingDriftCount, Is.EqualTo(1));
            Assert.That(crnAuto.Diagnostics, Has.Some.Contains("AUTO_ATTACK_STEP_LIMIT_MISMATCH"));

            // 4. 정상 + 비적격 혼합: 정상 쌍 1개만 유효 분모, 비적격 쌍 1개는 제외
            var holdoutB2 = new OfficialValidatedRunInput(resB2, req2, policy, _catalog, OfficialSeedSetKind.Holdout, telemetry: telB2);
            var crnMixed = Engine.CompareCrnInputs("FinalHp", "ScopedRun", "A", "B", "Mixed valid+invalid",
                new[] { validA1, validA2 }, new[] { validB1, holdoutB2 }, (i, v) => i.Result.FinalHp);
            Assert.That(crnMixed.ValidPairCount, Is.EqualTo(1));
            Assert.That(crnMixed.UncomparableSettingDriftCount, Is.EqualTo(1));
            Assert.That(crnMixed.Pairs.Single().Seed, Is.EqualTo(2026L));
        }

        // ---------- PM-F04-R (§9.3): 제시 미선택·상점 획득·이벤트 획득·획득 후 제거·함정 제거·유물 발동 적격 ----------

        [Test]
        public void F04R_SeparatesOfferUnpickedShopEventAcquisitionsRemovedAfterAcquisitionAndTrapAcquisition()
        {
            // EXEC-05 수정군 A (A09): 합성 산식 검증은 실제 공식 런 평가(Engine.Evaluate)와 경계를 분리해
            // BuildCardStats / BuildTrapStats 직접 집계 경계에서 검증한다.
            const string unpickedCard = "RD15_C_BEA_SK01";
            const string eventCard = "RD15_C_BEA_SK02";
            var offers = new[]
            {
                new OfficialCardOfferObservation(unpickedCard, wasEligible: true, wasPicked: false, wasAcquired: false, "BattleReward")
            };
            var acqs = new[]
            {
                new OfficialCardAcquisition(90001, BellTrap, "Shop", "F2-N6", 1),
                new OfficialCardAcquisition(90002, eventCard, "Event", "F1-N3", 1)
            };
            var removals = new[]
            {
                new OfficialCardRemoval(90001, BellTrap, "Shop", "F3-N6")
            };
            var synthResult = new OfficialSimResult { ClassId = "BEA", Outcome = OfficialSimOutcome.Victory };
            synthResult.FinalDeckCardIds.Add(eventCard);
            var synthTel = new OfficialRunTelemetry(Array.Empty<OfficialBattleTelemetry>(), null, offers, acqs,
                startingRelicIds: Array.Empty<string>(), cardRemovals: removals);
            var synthRec = new Engine.ProcessedRunRecord
            {
                Input = new OfficialValidatedRunInput(synthResult, (OfficialSimRequest)null, null, _catalog,
                    sourceKind: OfficialRunSourceKind.PreparedTestFixture, cardOffers: offers, telemetry: synthTel),
                Validation = new OfficialConsumerValidationReport(true, null, null, OfficialSimUsageKind.FullRun, true, true, true, false, null)
            };
            var officialCards = new HashSet<string>(_catalog.OfficialCardIds, StringComparer.Ordinal);
            var officialTraps = _catalog.OfficialCardIds.Select(id => _catalog.Cards.Get(id)).Where(c => c != null && c.Trap != null).ToArray();
            var byCard = Engine.BuildCardStats(new[] { synthRec }, new[] { synthRec }, officialCards);
            var byTrap = Engine.BuildTrapStats(new[] { synthRec }, new[] { synthRec }, officialTraps);

            // 제시 후 미선택: Offered=1, Eligible=1, Picked=0, Acquired=0, PickRate=0.0
            var unpickedStat = byCard.Single(c => c.CardId == unpickedCard);
            Assert.That((unpickedStat.OfferedCount, unpickedStat.EligibleOfferCount, unpickedStat.PickedCount, unpickedStat.AcquiredCount), Is.EqualTo((1, 1, 0, 0)));
            Assert.That(unpickedStat.PickRate.Value, Is.EqualTo(0.0).Within(1e-12));

            // 상점에서 획득 후 제거된 BellTrap: AcquiredCount=1, ShopAcquiredCount=1, RemovedAfterAcquisitionCount=1, EndDeckCopyCount=0
            var bellCard = byCard.Single(c => c.CardId == BellTrap);
            Assert.That((bellCard.AcquiredCount, bellCard.ShopAcquiredCount, bellCard.RemovedAfterAcquisitionCount, bellCard.EndDeckCopyCount), Is.EqualTo((1, 1, 1, 0)));
            var bellTrap = byTrap.Single(t => t.CardId == BellTrap);
            Assert.That((bellTrap.AcquiredCount, bellTrap.RemovedAfterAcquisitionCount, bellTrap.EndDeckCopyCount), Is.EqualTo((1, 1, 0)),
                "함정 획득 수는 종료 덱 보유 수(0)가 아니라 실제 획득 장부(1)여야 한다");

            // 이벤트에서 획득한 카드: AcquiredCount=1, EventAcquiredCount=1
            var eventStat = byCard.Single(c => c.CardId == eventCard);
            Assert.That((eventStat.AcquiredCount, eventStat.EventAcquiredCount, eventStat.ShopAcquiredCount), Is.EqualTo((1, 1, 0)));
        }

        [Test]
        public void F04R_F08R_RelicOpportunityExcludesUntriggerableCasesAndCountsTrueTriggerableCases()
        {
            // 1. 아군 광역 피해는 적 광역 유물(RD17-B04) 발동 기회가 아니다
            var battle = new BattleContext(93) { DataVersion = "RD18-V1.0", Cards = _catalog.Cards, EnemyKits = new EnemyKitCatalog() };
            battle.Player = new RuntimePlayer("P", 80, new RuntimeDeck(Array.Empty<RuntimeCard>(), battle.Random));
            battle.EventSink = new RecordingBattleEventSink();
            battle.Relics.Add(RelicIds.BossCrownShard);
            battle.Relics.Add(RelicIds.BossAntidoteMoss);
            OfficialRelicEffects.Attach(battle);
            var collector = new OfficialBattleMeasurementCollector(_catalog, 0, 1, "TEST", Array.Empty<string>(), new[] { RelicIds.BossCrownShard, RelicIds.BossAntidoteMoss }, battle);
            battle.MeasurementObserver = collector;

            var ally = new RuntimeMonster("A1", "RD15_C_NEC_SM01", 20, 2, 0, null, false);
            battle.Field.TrySummonAlly(ally, SlotPosition.Front, battle);
            var enemy = new RuntimeEnemy("E1", "K1", 20, 2, 0, false);
            battle.Field.PlaceEnemy(enemy, SlotPosition.Front, battle);

            // 아군 광역 피해 + 적 Poison 부여(하지만 Poison 틱 전 종료) -> B04, B02 모두 발동 기회 없음
            battle.ExecuteJudgment(new JudgmentInputRecord("UntriggerableRelics"), c =>
            {
                c.CurrentMeasurementSource = new BattleMeasurementSource(BattleMeasurementSourceKind.SkillCard, "RD15_C_ELE_SK05");
                c.Queue.EnqueueMain(new DamageAction { Source = c.Player, Target = enemy, BaseDamage = 3, IsArea = true, EventSource = BattleEventSource.Area });
                c.Queue.Process();
                c.RunWithOrigin(new StatusOrigin { Source = BattleEventSource.EnemyAction, Actor = enemy },
                    new BattleMeasurementSource(BattleMeasurementSourceKind.Enemy, "E1"),
                    () => ally.Statuses.Apply(StatusType.Poison, 2, c));
            });

            var telUntrig = collector.FinalizeBattle(battle, new OfficialSimBattleRecord { EncounterId = "TEST", Kind = NodeKind.Battle, CoreOutcome = BattleOutcome.Victory }, "ELE", 1L);
            Assert.That(telUntrig.RelicOpportunityIds, Does.Not.Contain(RelicIds.BossCrownShard), "아군 광역 피해는 B04 발동 기회가 아니다");
            Assert.That((battle.OfficialRelics.B04Used, battle.Player.Shield, telUntrig.RelicTriggerCounts.ContainsKey(RelicIds.BossCrownShard)), Is.EqualTo((false, 0, false)), "보유해도 아군 광역에는 발동하지 않는다");
            Assert.That(telUntrig.RelicOpportunityIds, Does.Not.Contain(RelicIds.BossAntidoteMoss), "Poison 틱이 일어나지 않은 전투는 B02 발동 기회가 아니다");

            // 2. 적 광역 피해가 실제로 플레이어 측에 들어오면 B04 발동 기회로 집계되고 보유 시 실제 발동된다
            var battleTrig = new BattleContext(94) { DataVersion = "RD18-V1.0", Cards = _catalog.Cards, EnemyKits = new EnemyKitCatalog() };
            battleTrig.Player = new RuntimePlayer("P", 80, new RuntimeDeck(Array.Empty<RuntimeCard>(), battleTrig.Random));
            battleTrig.EventSink = new RecordingBattleEventSink();
            battleTrig.Relics.Add(RelicIds.BossCrownShard);
            OfficialRelicEffects.Attach(battleTrig);
            var colTrig = new OfficialBattleMeasurementCollector(_catalog, 0, 1, "TEST", Array.Empty<string>(), new[] { RelicIds.BossCrownShard }, battleTrig);
            battleTrig.MeasurementObserver = colTrig;
            var enemyAoe = new RuntimeEnemy("E1", "K1", 20, 4, 0, false);
            battleTrig.Field.PlaceEnemy(enemyAoe, SlotPosition.Front, battleTrig);

            battleTrig.ExecuteJudgment(new JudgmentInputRecord("EnemyAoE"), c =>
            {
                c.Queue.EnqueueMain(new DamageAction { Source = enemyAoe, Target = c.Player, BaseDamage = 4, IsArea = true, EventSource = BattleEventSource.EnemyAction });
                c.Queue.Process();
            });
            var telTrig = colTrig.FinalizeBattle(battleTrig, new OfficialSimBattleRecord { EncounterId = "TEST", Kind = NodeKind.Battle, CoreOutcome = BattleOutcome.Victory }, "ELE", 1L);
            Assert.That(telTrig.RelicOpportunityIds, Does.Contain(RelicIds.BossCrownShard));
            Assert.That(telTrig.RelicTriggerCounts[RelicIds.BossCrownShard], Is.EqualTo(1));
        }

        // ---------- PM-F05-R (§10.4): 실제 G0 vs 관측 누락 null 분리 & ArmEvidence TCR-1/중복/시드 검증 ----------

        [Test]
        public void F05R_DistinguishesRealG0FromMissingObservationAndBlocksTcr1InvalidArms()
        {
            // 1. 관측 누락(null) vs 실제 G0(빈 목록)
            var missingTel = new OfficialRunTelemetry(Array.Empty<OfficialBattleTelemetry>(), null, null, startingRelicIds: null);
            Assert.That(missingTel.StartingRelicIds, Is.Null);
            Assert.That(missingTel.HasObservedStartingRelics, Is.False);

            var realG0Tel = new OfficialRunTelemetry(Array.Empty<OfficialBattleTelemetry>(), null, null, startingRelicIds: Array.Empty<string>());
            Assert.That(realG0Tel.StartingRelicIds, Is.Not.Null);
            Assert.That(realG0Tel.StartingRelicIds.Count, Is.EqualTo(0));
            Assert.That(realG0Tel.HasObservedStartingRelics, Is.True);

            // 2. 관측 누락 ArmEvidence는 G0_STARTING_RELIC_OBSERVATION_MISSING으로 명시 거부
            var missingArm = new StartingRelicArmEvidence("NEC", OfficialStrategyPolicyIds.Tempo, "1.0", 2026L, 2026L, "S", _catalog.ContentFingerprint,
                OfficialRunSourceKind.NaturalBotSimulation, OfficialSeedSetKind.Holdout, true, true, startingRelicIds: null, isTcr1Valid: true);
            var realG0Arm = new StartingRelicArmEvidence("NEC", OfficialStrategyPolicyIds.Tempo, "1.0", 2026L, 2026L, "S", _catalog.ContentFingerprint,
                OfficialRunSourceKind.NaturalBotSimulation, OfficialSeedSetKind.Holdout, true, true, startingRelicIds: Array.Empty<string>(), isTcr1Valid: true);
            var g1Arm = new StartingRelicArmEvidence("NEC", OfficialStrategyPolicyIds.Tempo, "1.0", 2026L, 2026L, "S", _catalog.ContentFingerprint,
                OfficialRunSourceKind.NaturalBotSimulation, OfficialSeedSetKind.Holdout, true, true, startingRelicIds: new[] { RelicIds.NormalBoneCharm }, isTcr1Valid: true);
            var g2Arm = new StartingRelicArmEvidence("NEC", OfficialStrategyPolicyIds.Tempo, "1.0", 2026L, 2026L, "S", _catalog.ContentFingerprint,
                OfficialRunSourceKind.NaturalBotSimulation, OfficialSeedSetKind.Holdout, true, true, startingRelicIds: new[] { RelicIds.StarterCrown }, isTcr1Valid: true);

            var rowRealG0 = new StartingRelicPairedSeedObservation(2026L, "NEC", OfficialStrategyPolicyIds.Tempo, _catalog.ContentFingerprint, true, true, true,
                g0Evidence: realG0Arm, g1Evidence: g1Arm, g2Evidence: g2Arm);
            Assert.That(Engine.VerifyStartingRelicEvidence(rowRealG0), Is.Empty, "실제 G0/G1/G2 근거는 통과해야 한다");

            var rowMissingG0 = new StartingRelicPairedSeedObservation(2026L, "NEC", OfficialStrategyPolicyIds.Tempo, _catalog.ContentFingerprint, true, true, true,
                g0Evidence: missingArm, g1Evidence: g1Arm, g2Evidence: g2Arm);
            Assert.That(Engine.VerifyStartingRelicEvidence(rowMissingG0), Does.Contain("G0_STARTING_RELIC_OBSERVATION_MISSING"));

            // 3. TCR-1 무효 런으로 만든 StartingRelicArmEvidence는 G*_TCR1_INVALID로 차단
            var policy = OfficialStrategyPolicies.CreateTempo(_catalog);
            var req = new OfficialSimRequest { ClassId = "NEC", Seed = 2026L, Scope = OfficialSimScope.SingleBattle, MaxFloor = 1 };
            var bareRun = new OfficialValidatedRunInput(_sim.Run(req, policy), req, policy, _catalog);
            var invalidArm = StartingRelicArmEvidence.From(bareRun);
            Assert.That(invalidArm.IsTcr1Valid, Is.False);
            var rowTcrInvalid = new StartingRelicPairedSeedObservation(2026L, "NEC", OfficialStrategyPolicyIds.Tempo, _catalog.ContentFingerprint, false, false, false,
                g0Evidence: invalidArm, g1Evidence: g1Arm, g2Evidence: g2Arm);
            Assert.That(Engine.VerifyStartingRelicEvidence(rowTcrInvalid), Does.Contain("G0_TCR1_INVALID"));
        }

        // ---------- PM-F06-R (§11.3): 오류 상태 분리 및 경계 h 직전/직후 성과·자원 동일 경계 ----------

        [Test]
        public void F06R_SeparatesExecutionErrorFromOngoingAndAlignsPerformanceResourceAndAuxAtHorizonBoundary()
        {
            // 1. 불법 명령 전투는 ONGOING이 아니라 IllegalCommand + Invalid
            var badPolicy = new IllegalBattlePolicy();
            var c01Err = DlHbeEvaluator.EvaluateHCombat01(_sim, "NEC", "ENC.F1.N1", badPolicy, 2026L, 2026);
            Assert.That(c01Err.AllHorizonsValid, Is.False);
            Assert.That(c01Err.Horizons.All(h => h.ExecutionStatus == DlHbeHorizonExecutionStatus.IllegalCommand && h.Performance.Res == DlHbeOutcomeRank.Invalid && !h.IsValidEvaluation), Is.True);

            // 2. 정상 전투 h=1 경계: 성과·자원·참고 지표가 모두 h=1 종료 시점을 참조하며 h=2 턴 시작 효과가 섞이지 않는다
            var c01Ok = DlHbeEvaluator.EvaluateHCombat01(_sim, "NEC", "ENC.F1.B1", OfficialStrategyPolicies.CreateTempo(_catalog), 2026L, 2026);
            Assert.That(c01Ok.AllHorizonsValid, Is.True);
            var h1 = c01Ok.Horizons.Single(h => h.Horizon == 1);
            var h3 = c01Ok.Horizons.Single(h => h.Horizon == 3);
            Assert.That(h1.ExecutionStatus, Is.EqualTo(DlHbeHorizonExecutionStatus.Normal));
            Assert.That(h1.ActualTerminalRound, Is.EqualTo(1));
            Assert.That(h1.Resource.CCard, Is.LessThanOrEqualTo(h3.Resource.CCard));
            Assert.That(h1.Resource.CCr, Is.LessThanOrEqualTo(h3.Resource.CCr));
            Assert.That(h1.Auxiliary.REnd, Is.EqualTo(1));
        }

        // ---------- PM-F07-R (§12.3): 동일 카드 순서·다른 슬롯 경로 구분 & 초기 상태 불일치 차단 ----------

        [Test]
        public void F07R_DistinguishesSameCardOrderWithDifferentSlotsAndRejectsDifferentInitialStatesInSynergy()
        {
            const string summonCard = "RD15_C_NEC_SM01";
            const string shieldCard = "RD15_C_COM_SS02"; // 엄폐: 시작 덱 포함, 대상 아군 슬롯(Front vs Middle) 선택 가능
            // 1. 동일 카드 순서 [소환(Front) -> 소환(Middle) -> 보호막(대상 슬롯 선택)]이 1턴에 합법 실행되는 결정적 시드 선택
            OfficialSimCommand ChooseTarget(OfficialSimState s, IReadOnlyList<OfficialSimCommand> plays, bool pickFirstSlot)
            {
                int allies = s.Battle.Allies.Count(a => a.Occupied);
                if (allies < 2)
                    return plays.FirstOrDefault(c => c.CardId == summonCard);
                var shields = plays.Where(c => c.CardId == shieldCard && c.PickKeys.Count > 0)
                    .OrderBy(c => c.PickKeys[0], StringComparer.Ordinal).ToArray();
                if (shields.Length >= 2)
                    return pickFirstSlot ? shields[0] : shields[shields.Length - 1];
                return null;
            }

            DlHbeBudgetCandidate pathFront = null;
            DlHbeBudgetCandidate pathMiddle = null;
            int selectedSeed = -1;
            for (int seed = 1; seed <= 200; seed++)
            {
                var pf = DlHbeEvaluator.RunTargetedCorePath(_sim, "NEC", "ENC.F1.B1", seed, seed, 1, 3, shieldCard, "shield_front",
                    (s, plays) => ChooseTarget(s, plays, pickFirstSlot: true));
                if (!pf.ContainsTargetCard) continue;
                var pm = DlHbeEvaluator.RunTargetedCorePath(_sim, "NEC", "ENC.F1.B1", seed, seed, 1, 3, shieldCard, "shield_middle",
                    (s, plays) => ChooseTarget(s, plays, pickFirstSlot: false));
                if (pm.ContainsTargetCard)
                {
                    selectedSeed = seed;
                    pathFront = pf;
                    pathMiddle = pm;
                    break;
                }
            }

            Assert.That(selectedSeed, Is.GreaterThan(0), "1턴에 소환 2장 + 대상 선택 보호막 1장이 합법 실행되는 공식 시드가 존재해야 한다");
            Assert.That(pathFront.IsLegalPath && pathMiddle.IsLegalPath, Is.True);
            Assert.That(pathFront.InitialStateHash, Is.EqualTo(pathMiddle.InitialStateHash));
            Assert.That(pathFront.SlotPlacementSignature, Does.Contain("@Slot:Front"));
            Assert.That(pathFront.SlotPlacementSignature, Does.Contain("@Slot:Middle"));
            Assert.That(pathFront.SlotPlacementSignature, Does.Contain(shieldCard + "@"));
            Assert.That(pathFront.SlotPlacementSignature, Is.Not.EqualTo(pathMiddle.SlotPlacementSignature),
                "동일 카드 순서라도 실제 대상 슬롯이 다르면 배치 서명이 달라야 한다");
            // Front 보호막 vs Middle 보호막은 실제 1라운드 적 공격 흡수량이 달라 다른 SDef 성과를 낸다
            Assert.That(pathFront.Performance.SDef, Is.Not.EqualTo(pathMiddle.Performance.SDef),
                "서로 다른 슬롯 대상은 실제 다른 전투 성과를 만들어야 한다");

            // 동일 카드 순서 + 동일 슬롯은 동일한 서명과 결과를 낸다
            var pathFrontRepeat = DlHbeEvaluator.RunTargetedCorePath(_sim, "NEC", "ENC.F1.B1", selectedSeed, selectedSeed, 1, 3, shieldCard, "shield_front_repeat",
                (s, plays) => ChooseTarget(s, plays, pickFirstSlot: true));
            Assert.That(pathFrontRepeat.SlotPlacementSignature, Is.EqualTo(pathFront.SlotPlacementSignature));
            Assert.That(pathFrontRepeat.Performance.SDef, Is.EqualTo(pathFront.Performance.SDef));

            // 서로 다른 초기 상태 해시 경로의 H-SYNERGY-01 비교 차단
            DlHbeBudgetCandidate C(string id, string hash) => new DlHbeBudgetCandidate(
                id, 1, true, id != "0",
                new DlHbePerformanceVector(DlHbeOutcomeRank.Ongoing, 5, 0, 4, 1, 80),
                new DlHbeResourceVector(1, 1),
                initialStateHash: hash);
            var synMismatch = DlHbeEvaluator.EvaluateHSynergy01("A", "B", 1, 3, C("0", "H1"), C("A", "H1"), C("B", "H2"), C("AB", "H1"));
            Assert.That(synMismatch.IsDefined, Is.False);
            Assert.That(synMismatch.UndefinedReason, Is.EqualTo("INITIAL_STATE_MISMATCH_AMONG_4_PATHS"));
        }

        // ---------- PM-F08-R (§13.3): 층별 제공 이벤트 필터링 ----------

        [Test]
        public void F08R_DominatedEventOptionsExcludesEventsNotOfferedOnFloorAndIncludesOfferedEvents()
        {
            var floor1 = DlHbeEvaluator.EvaluateEventOutcomes(_catalog, floor: 1, gold: 88, hp: 60, maxHp: 80, deckSize: 10);
            var notOfferedFloor1 = new HashSet<string>(floor1.Where(o => !o.OfferedOnFloor).Select(o => o.EventId), StringComparer.Ordinal);
            Assert.That(notOfferedFloor1, Is.Not.Empty);

            var dom1 = DlHbeEvaluator.FindDominatedEventOptions(floor1);
            Assert.That(dom1.Any(d => notOfferedFloor1.Contains(d.EventId)), Is.False,
                "1층에서 미제공되는 이벤트가 1층 지배 평가 결과에 섞이면 안 된다");

            // 같은 이벤트(EVT_CURSED_CHEST)가 제공되는 2층에서는 정상적으로 지배 관계가 검출된다
            var floor2 = DlHbeEvaluator.EvaluateEventOutcomes(_catalog, floor: 2, gold: 88, hp: 60, maxHp: 80, deckSize: 10);
            Assert.That(floor2.Any(o => o.EventId == "EVT_CURSED_CHEST" && o.OfferedOnFloor), Is.True);
            var dom2 = DlHbeEvaluator.FindDominatedEventOptions(floor2);
            Assert.That(dom2.Any(d => d.EventId == "EVT_CURSED_CHEST" && d.DominatedOption == 3 && d.DominatingOption == 2), Is.True);
        }

        // ---------- PM-F09-R (§14.3): 결정적 JSON 상세 (CRN 쌍·부적격 건수·실제 분자·분리된 전략 기여도·순서 독립) ----------

        [Test]
        public void F09R_CanonicalJsonPreservesCrnPairsIneligibleCountsNumeratorsAndSeparatedStrategyTotals()
        {
            var plan = OfficialSeedPlan.CreateGrid("f09r", new[] { "NEC" }, new[] { OfficialStrategyPolicyIds.Tempo }, new[] { 2026L, 2027L },
                OfficialSimScope.SingleBattle, 1, OfficialSeedSetKind.TestOnly, isOfficialSeedSet: false);
            var runs = OfficialStatisticsRunner.ExecuteSeedPlan(plan, _sim);
            var crn = Engine.CompareCrnInputs("FinalHp", "ScopedRun", "A", "B", "identity", runs, runs, (i, v) => i.Result.FinalHp);

            var repA = Engine.Evaluate(new OfficialStatisticsEvaluationRequest
            {
                RequestId = "f09r-json",
                Catalog = _catalog,
                SeedPlan = plan,
                Inputs = runs,
                CrnComparisons = new[] { crn }
            });
            var repB = Engine.Evaluate(new OfficialStatisticsEvaluationRequest
            {
                RequestId = "f09r-json",
                Catalog = _catalog,
                SeedPlan = plan,
                Inputs = runs.Reverse().ToArray(),
                CrnComparisons = new[] { crn }
            });

            string jsonA = Engine.ToCanonicalJson(repA, includeNonDeterministicMetadata: false);
            string jsonB = Engine.ToCanonicalJson(repB, includeNonDeterministicMetadata: false);
            Assert.That(jsonA, Is.EqualTo(jsonB), "입력 순서 변경 시 바이트 단위 동일 JSON 유지");

            using var doc = JsonDocument.Parse(jsonA);
            var root = doc.RootElement;
            Assert.That(root.GetProperty("population").TryGetProperty("perMetricDenominators", out _), Is.True);
            Assert.That(root.GetProperty("population").TryGetProperty("legacyCardIdRejections", out _), Is.True);

            var crnEl = root.GetProperty("crnComparisons")[0];
            Assert.That(crnEl.GetProperty("ineligibleResultCount").GetInt32(), Is.EqualTo(0));
            Assert.That(crnEl.GetProperty("isMeanComputable").GetBoolean(), Is.True);
            Assert.That(crnEl.GetProperty("diagnostics").ValueKind, Is.EqualTo(JsonValueKind.Array));
            var pairsEl = crnEl.GetProperty("pairs");
            Assert.That(pairsEl.GetArrayLength(), Is.EqualTo(2));
            Assert.That(pairsEl[0].GetProperty("seed").GetInt64(), Is.EqualTo(2026L));
            Assert.That(pairsEl[0].TryGetProperty("difference", out _), Is.True);

            var strat0 = root.GetProperty("tcr1Summary").GetProperty("strategies")[0];
            Assert.That(strat0.TryGetProperty("fullRunContributionByCategory", out _), Is.True);
            Assert.That(strat0.TryGetProperty("transitionContributionByCategory", out _), Is.True);
            Assert.That(strat0.TryGetProperty("postFormationPureContributionByCategory", out _), Is.True);
            Assert.That(strat0.TryGetProperty("postFormationPureBossContributionByCategory", out _), Is.True);

            var relic0 = root.GetProperty("byRelic")[0];
            Assert.That(relic0.TryGetProperty("ownedWins", out _), Is.True);
            var trap0 = root.GetProperty("byTrap")[0];
            Assert.That(trap0.TryGetProperty("endDeckCopyCount", out _), Is.True);
            Assert.That(trap0.TryGetProperty("removedAfterAcquisitionCount", out _), Is.True);
            if (root.GetProperty("byCard").GetArrayLength() > 0)
            {
                var card0 = root.GetProperty("byCard")[0];
                Assert.That(card0.TryGetProperty("shopAcquiredCount", out _), Is.True);
                Assert.That(card0.TryGetProperty("eventAcquiredCount", out _), Is.True);
                Assert.That(card0.TryGetProperty("removedAfterAcquisitionCount", out _), Is.True);
                Assert.That(card0.TryGetProperty("ownedWinCount", out _), Is.True);
            }
        }

        private sealed class IllegalBattlePolicy : IOfficialSimulationPolicy
        {
            public string PolicyId => "illegal-test-policy";
            public string PolicyVersion => "1.0";
            public void BeginRun(OfficialSimRunContext context) { }
            public void BeginBattle(OfficialSimBattleContext context) { }
            public OfficialSimCommand SelectCommand(OfficialSimState state, IReadOnlyList<OfficialSimCommand> legalCommands) =>
                new OfficialSimCommand(OfficialSimCommandKind.PlayCard, "battle:play:999999", cardInstanceId: 999999, cardId: "NON_EXISTENT");
        }
    }
}
