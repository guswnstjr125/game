using System;
using System.Collections.Generic;
using System.Linq;
using DarkLegion.Core;
using DarkLegion.Sim;
using NUnit.Framework;

namespace DarkLegion.Core.Tests
{
    [TestFixture]
    [Category("IMP_063")]
    public sealed class Imp063DlHbeAndIntegrationTests
    {
        private const string ExpectedFingerprint = "e6f0945dc151cd5fa0f573ec0f21f76afeb0a9e63f49aebebca2f0c01e78fef4";

        private OfficialProductCatalog _catalog;
        private OfficialCoreSimulator _sim;

        [OneTimeSetUp]
        public void OneTimeSetUp()
        {
            _catalog = DesignDataFiles.LoadOfficial();
            _sim = new OfficialCoreSimulator(_catalog);
        }

        // ---------- V11: DL-HBE v1 공식 17산식 각각 정상·경계·독립 기대값 검증 ----------

        [Test]
        public void V11_Gate1_HStat01AndHStat02_EvaluateAll2500PairsWithLowerBounds()
        {
            var s01 = DlHbeEvaluator.EvaluateHStat01(_catalog);
            Assert.That(s01.AllyCount, Is.EqualTo(100));
            Assert.That(s01.EnemyCount, Is.EqualTo(25));
            Assert.That(s01.PairCount, Is.EqualTo(2500));
            Assert.That(s01.UsesRealOfficialEnemiesOnly, Is.True);

            // 독립 손검산: 첫 아군 몬스터와 RD16-N11 (HP 8, ATK 2, DEF 0) 대조
            var firstAllyRow = _catalog.Raw.Schema.RowsOf(SchemaTableNames.AllyMonsterDef)
                .OrderBy(r => r.Str("id"), StringComparer.Ordinal).First();
            var n11 = _catalog.Combat.Enemy("RD16-N11");
            var pair = s01.Pairs.Single(p => p.AllyMonsterId == firstAllyRow.Str("id") && p.EnemyId == "RD16-N11");
            int expDOut = Math.Max(1, firstAllyRow.Int("atk") - n11.Def);
            int expDIn = Math.Max(1, n11.Atk - firstAllyRow.Int("def"));
            int expN = (firstAllyRow.Int("hp") + expDIn - 1) / expDIn;
            int expK = (n11.Hp + expDOut - 1) / expDOut;
            Assert.That(pair.DOut, Is.EqualTo(expDOut));
            Assert.That(pair.DIn, Is.EqualTo(expDIn));
            Assert.That(pair.NHits, Is.EqualTo(expN));
            Assert.That(pair.KHits, Is.EqualTo(expK));

            // H-STAT-02: 전체 2,500행 평가 및 하한 경계(HP>=1, ATK>=0, DEF>=0)
            var s02 = DlHbeEvaluator.EvaluateHStat02(_catalog);
            Assert.That(s02.EvaluatedRowCount, Is.EqualTo(2500));
            // DEF=0인 아군 몬스터는 DEF-1에서 ClampedAtLowerBound == true
            var defZeroAlly = _catalog.Raw.Schema.RowsOf(SchemaTableNames.AllyMonsterDef).First(r => r.Int("def") == 0);
            var defZeroRow = s02.Rows.First(r => r.AllyMonsterId == defZeroAlly.Str("id"));
            Assert.That(defZeroRow.DefMinus1.ClampedAtLowerBound, Is.True);
            Assert.That(defZeroRow.DefMinus1.DeltaDIn, Is.EqualTo(0));
        }

        [Test]
        public void V11_Gate2_HCombat01_HEffect01_HClass01_HEnemy01_HBoss01_HEncounter01()
        {
            // H-COMBAT-01: 실제 Core BattleContext 경계 h={1,3,5,10} + 조기 종료 고정
            var c01 = DlHbeEvaluator.EvaluateHCombat01(_sim, "NEC", "ENC.F1.N1", OfficialStrategyPolicies.CreateTempo(_catalog), 2026L, 2026);
            Assert.That(c01.ReusedOfficialCoreBattleContext, Is.True);
            Assert.That(c01.Horizons.Select(x => x.Horizon).ToArray(), Is.EqualTo(new[] { 1, 3, 5, 10 }));
            var terminalSnap = c01.Horizons.FirstOrDefault(x => x.Performance.Res != DlHbeOutcomeRank.Ongoing);
            if (terminalSnap != null)
            {
                foreach (var later in c01.Horizons.Where(x => x.Horizon > terminalSnap.Horizon))
                {
                    Assert.That(later.FrozenFromEarlyExit, Is.True);
                    Assert.That(later.Performance.DOff, Is.EqualTo(terminalSnap.Performance.DOff), "조기 종료 후 사후 효과 가산 금지");
                    Assert.That(later.Performance.SPl, Is.EqualTo(terminalSnap.Performance.SPl));
                }
            }

            // H-EFFECT-01: 독립 손검산
            // Normal: floor((10 * 1.5 * 0.75 - 2) * 1.25) - 1 = floor((11.25 - 2)*1.25) - 1 = floor(11.5625) - 1 = 10
            var eff01 = DlHbeEvaluator.EvaluateHEffect01(
                new DamageRequest { BaseDamage = 10, IsCritical = true, Multiplier = 1.0, AttackerWeak = true, TargetDef = 2, TargetVulnerable = true, FlatReduction = 1 },
                new DamageRequest { BaseDamage = 0, Multiplier = 1.0, TargetDef = 0 },
                new DamageRequest { BaseDamage = 5, Multiplier = 1.0, TargetDef = 2 },
                reflectAmount: 4,
                incomingDamageToShield: 10, targetShield: 6, targetHp: 20,
                executionTargetHp: 15,
                healCurrentHp: 75, healMaxHp: 80, healRequested: 10,
                burnInitialStacks: 25, burnTicks: 3, // cap 20 -> 20+19+18 = 57
                poisonInitialStacks: 25, poisonTicks: 3); // cap 20 -> 20*3 = 60
            Assert.That(eff01.NormalAttackDamage, Is.EqualTo(10));
            Assert.That(eff01.CounterZeroAtkDamage, Is.EqualTo(0), "ATK<=0 반격 피해 0");
            Assert.That(eff01.CounterPositiveAtkDamage, Is.EqualTo(3));
            Assert.That(eff01.FixedReflectDamage, Is.EqualTo(4));
            Assert.That(eff01.ShieldAbsorbed, Is.EqualTo(6));
            Assert.That(eff01.HpDamageAfterShield, Is.EqualTo(4));
            Assert.That(eff01.ExecutionLostHp, Is.EqualTo(15));
            Assert.That(eff01.ExecutionShieldAbsorbed, Is.EqualTo(0));
            Assert.That(eff01.ActualHeal, Is.EqualTo(5));
            Assert.That(eff01.Overheal, Is.EqualTo(5));
            Assert.That(eff01.CumulativeBurnDamage, Is.EqualTo(57));
            Assert.That(eff01.CumulativePoisonDamage, Is.EqualTo(60));

            // H-CLASS-01
            var cl01 = DlHbeEvaluator.EvaluateHClass01(_catalog);
            Assert.That(cl01.Classes.Count, Is.EqualTo(4));
            Assert.That(cl01.TotalFusionRecipes, Is.EqualTo(7));
            Assert.That(cl01.TotalEvolutionPaths, Is.EqualTo(8));
            Assert.That(cl01.TotalOfficialTraps, Is.EqualTo(10));
            Assert.That(cl01.Classes.All(c => c.TopC2ContractVerified), Is.True);

            // H-ENEMY-01: 25종 + 5층 EliteDelta 손검산 (F1 normals HP=8,10,8 -> mean 26/3; Elite L1 HP=16 -> delta = 16 - 26/3 = 22/3)
            var en01 = DlHbeEvaluator.EvaluateHEnemy01(_catalog);
            Assert.That(en01.Enemies.Count, Is.EqualTo(25));
            Assert.That(en01.EliteDeltas.Count, Is.EqualTo(5));
            var f1Delta = en01.EliteDeltas.Single(d => d.Floor == 1);
            Assert.That(f1Delta.DeltaHp, Is.EqualTo(16.0 - (26.0 / 3.0)).Within(1e-12));

            // H-BOSS-01: 5보스 × 10단계, B4 처형 3·6·9, B5 2페이즈 HP<=25·AoE 4
            var b01 = DlHbeEvaluator.EvaluateHBoss01(_catalog);
            Assert.That(b01.Bosses.Count, Is.EqualTo(5));
            Assert.That(b01.Bosses.All(b => b.Steps.Count == 10), Is.True);
            var b4 = b01.Bosses.Single(b => b.BossId == "RD16-B4");
            Assert.That(b4.ExecuteSteps, Is.EqualTo(new[] { 3, 6, 9 }));
            var b5 = b01.Bosses.Single(b => b.BossId == "RD16-B5");
            Assert.That(b5.PhaseMode, Is.EqualTo(OfficialBossPhaseMode.TwoPhase));
            Assert.That(b5.Phase2HpThreshold, Is.EqualTo(25));
            Assert.That(b5.Phase2AreaDamage, Is.EqualTo(4));

            // H-ENCOUNTER-01: 25편성 + R10 교착 감시 계약
            var enc01 = DlHbeEvaluator.EvaluateHEncounter01(_catalog);
            Assert.That(enc01.Encounters.Count, Is.EqualTo(25));
            Assert.That(enc01.Encounters.All(e => e.TotalHpBase > 0 && e.InitDpt > 0), Is.True);
            Assert.That(enc01.R10StallWatchNote, Does.Contain("never implemented as a product turn cap"));
        }

        [Test]
        public void V11_Gate3AndGate4_HSynergy01_HSynergy02_HRelic01_HBuff01_HCurse01_HFloor01_HEcon01()
        {
            // H-SYNERGY-01: I_h(A,B) = Y(AB) - Y(A) - Y(B) + Y(∅)
            var p0 = new DlHbeBudgetCandidate("0", 1, true, false, new DlHbePerformanceVector(DlHbeOutcomeRank.Ongoing, 4, 0, 0, 1, 80), new DlHbeResourceVector(0, 0));
            var pA = new DlHbeBudgetCandidate("A", 1, true, true, new DlHbePerformanceVector(DlHbeOutcomeRank.Ongoing, 7, 0, 1, 1, 80), new DlHbeResourceVector(1, 1));
            var pB = new DlHbeBudgetCandidate("B", 1, true, true, new DlHbePerformanceVector(DlHbeOutcomeRank.Ongoing, 6, 0, 2, 1, 80), new DlHbeResourceVector(1, 1));
            var pAB = new DlHbeBudgetCandidate("AB", 1, true, true, new DlHbePerformanceVector(DlHbeOutcomeRank.Win, 13, 1, 4, 1, 80), new DlHbeResourceVector(2, 2));
            var synOk = DlHbeEvaluator.EvaluateHSynergy01("A", "B", 1, 3, p0, pA, pB, pAB);
            Assert.That(synOk.IsDefined, Is.True);
            Assert.That(synOk.InteractionDOff, Is.EqualTo(13 - 7 - 6 + 4)); // +4 시너지
            Assert.That(synOk.InteractionSDef, Is.EqualTo(4 - 1 - 2 + 0)); // +1
            Assert.That(synOk.OutcomeRankTuple, Is.EqualTo("(Ongoing,Ongoing,Ongoing,Win)"));

            // 불법 경로 1개 포함 시 미정의
            var pIllegal = new DlHbeBudgetCandidate("AB_bad", 1, false, true, pAB.Performance, pAB.Resource);
            var synBad = DlHbeEvaluator.EvaluateHSynergy01("A", "B", 1, 3, p0, pA, pB, pIllegal);
            Assert.That(synBad.IsDefined, Is.False);
            Assert.That(synBad.UndefinedReason, Is.EqualTo("ILLEGAL_PATH_AMONG_4_PATHS"));

            // H-SYNERGY-02: 192카드 루프·상한 불변량 감사
            var syn02 = DlHbeEvaluator.EvaluateHSynergy02(_catalog);
            Assert.That(syn02.ScannedCardCount, Is.EqualTo(192));
            Assert.That(syn02.RuntimeCapViolations, Is.Empty);
            Assert.That(syn02.OfficialHandLimit, Is.EqualTo(10));
            Assert.That(syn02.OfficialShieldCap, Is.EqualTo(99));
            Assert.That(syn02.OfficialBurnCap, Is.EqualTo(20));
            Assert.That(syn02.OfficialPoisonCap, Is.EqualTo(20));
            Assert.That(syn02.OfficialFieldSlotCap, Is.EqualTo(4));

            // H-RELIC-01: 16유물 선스캔
            var r01 = DlHbeEvaluator.EvaluateHRelic01(_catalog);
            Assert.That(r01.RelicCount, Is.EqualTo(16));
            Assert.That(r01.ScannedCardCount, Is.EqualTo(192));
            Assert.That(r01.ScannedEnemyCount, Is.EqualTo(25));
            Assert.That(r01.Nbp4OrderVerified, Is.True);
            Assert.That(r01.DeltaZeroLimitNonConsumptionVerified, Is.True);
            Assert.That(r01.Relics.Single(x => x.RelicId == "RD17-N05").EligibleOfficialCardCount, Is.GreaterThan(0));
            Assert.That(r01.Relics.Single(x => x.RelicId == "RD17-B02").EligibleFloors, Is.EqualTo(new[] { 1 }));
            Assert.That(r01.Relics.Single(x => x.RelicId == "RD17-B03").EligibleFloors, Is.EqualTo(new[] { 1, 2 }));
            Assert.That(r01.Relics.Single(x => x.RelicId == "RD17-B04").EligibleFloors, Is.EqualTo(new[] { 1, 2, 3, 4 }));

            // H-BUFF-01: 3종 노드 버프, 45노드 정확 유리수 기대값 검증 (P3=0.30/0.70, P4/P6=1.05/0.00, P8=1.00/0.00)
            var buf01 = DlHbeEvaluator.EvaluateHBuff01(_catalog);
            Assert.That(buf01.OfficialNodeBuffIds.Count, Is.EqualTo(3));
            Assert.That(buf01.NodeExposures.Count, Is.EqualTo(45));
            var f1p3 = buf01.NodeExposures.Single(n => n.Floor == 1 && n.Position == 3);
            var f1p4 = buf01.NodeExposures.Single(n => n.Floor == 1 && n.Position == 4);
            var f1p6 = buf01.NodeExposures.Single(n => n.Floor == 1 && n.Position == 6);
            var f1p8 = buf01.NodeExposures.Single(n => n.Floor == 1 && n.Position == 8);
            Assert.That(f1p3.ExpectedCombats, Is.EqualTo(0.30).Within(1e-12));
            Assert.That(f1p3.ZeroCombatProbability, Is.EqualTo(0.70).Within(1e-12));
            Assert.That(f1p4.ExpectedCombats, Is.EqualTo(1.05).Within(1e-12));
            Assert.That(f1p4.ZeroCombatProbability, Is.EqualTo(0.0).Within(1e-12));
            Assert.That(f1p6.ExpectedCombats, Is.EqualTo(1.05).Within(1e-12));
            Assert.That(f1p8.ExpectedCombats, Is.EqualTo(1.00).Within(1e-12));

            // H-CURSE-01: 5종 저주 CUR_001(전투 생성·자동 소멸) vs CUR_002~005(런 덱 편입·상점 30G 제거)
            var cur01 = DlHbeEvaluator.EvaluateHCurse01(_catalog, referenceDeckSize: 10, drawsPerCombat: 15);
            Assert.That(cur01.Curses.Count, Is.EqualTo(5));
            Assert.That(cur01.Curses.All(c => c.HandTax.Value == 0.1 && !c.RestPurifyAllowed), Is.True);
            var cur001 = cur01.Curses.Single(c => c.CurseId == "CUR_001");
            Assert.That(cur001.LifecycleKind, Is.EqualTo(HCurseLifecycleKind.BattleGeneratedAutoRemoved));
            Assert.That(cur001.EntersPermanentRunDeck, Is.False);
            Assert.That(cur001.AutoRemovedAtBattleEnd, Is.True);
            Assert.That(cur001.ShopRemovalGoldCost, Is.Null);
            Assert.That(cur001.Playable, Is.True);
            foreach (var permCurse in cur01.Curses.Where(c => c.CurseId != "CUR_001"))
            {
                Assert.That(permCurse.LifecycleKind, Is.EqualTo(HCurseLifecycleKind.RunDeckPermanentUntilRemoved));
                Assert.That(permCurse.EntersPermanentRunDeck, Is.True);
                Assert.That(permCurse.ShopRemovalGoldCost, Is.EqualTo(30));
            }
            Assert.That(cur01.Curses.Single(c => c.CurseId == "CUR_002").Playable, Is.False);
            Assert.That(cur01.Curses.Single(c => c.CurseId == "CUR_004").Playable, Is.False);

            // H-FLOOR-01: 현행 EXEC-04 5층 보스 HP {28, 35, 40, 42, 55}
            var fl01 = DlHbeEvaluator.EvaluateHFloor01(_catalog);
            Assert.That(fl01.Floors.Select(f => f.BossHp).ToArray(), Is.EqualTo(new[] { 28, 35, 40, 42, 55 }));

            // H-ECON-01: G' = G + in - out >= 0, H' 상한, 상점 예산 35+60+25+30 = 150
            var ecLegal = DlHbeEvaluator.EvaluateHEcon01(150, 20, 150, 70, 80, 15, 1, 1, 1, 1);
            Assert.That(ecLegal.GoldAfter, Is.EqualTo(20));
            Assert.That(ecLegal.IsGoldValid, Is.True);
            Assert.That(ecLegal.ActualHeal, Is.EqualTo(10));
            Assert.That(ecLegal.HpAfter, Is.EqualTo(80));
            Assert.That(ecLegal.ShopTotalCost, Is.EqualTo(150));
            Assert.That(ecLegal.IsShopBudgetLegal, Is.True);

            var ecOver = DlHbeEvaluator.EvaluateHEcon01(149, 0, 150, 80, 80, 10, 1, 1, 1, 1);
            Assert.That(ecOver.IsGoldValid, Is.False);
            Assert.That(ecOver.IsShopBudgetLegal, Is.False);
        }

        // ---------- V12: H-BUDGET-01 Pareto 7성분·승패 우선·allow/ban·h_loss/h_pay ----------

        [Test]
        public void V12_Pareto_WinPriority7ComponentsTiePreservationBudgetAndPayback()
        {
            // 1. 승패 우선: WIN은 D_off가 낮고 비용이 높아도 ONGOING/LOSS를 지배한다
            var winLowDmg = new DlHbeBudgetCandidate("win", 1, true, true, new DlHbePerformanceVector(DlHbeOutcomeRank.Win, 1, 1, 0, 0, 1), new DlHbeResourceVector(3, 3));
            var ongoingHighDmg = new DlHbeBudgetCandidate("ongoing", 1, true, false, new DlHbePerformanceVector(DlHbeOutcomeRank.Ongoing, 99, 3, 50, 4, 80), new DlHbeResourceVector(0, 0));
            var lossHighDmg = new DlHbeBudgetCandidate("loss", 1, true, false, new DlHbePerformanceVector(DlHbeOutcomeRank.Loss, 99, 3, 50, 4, 0), new DlHbeResourceVector(0, 0));
            Assert.That(DlHbeEvaluator.Dominates(winLowDmg, ongoingHighDmg), Is.True);
            Assert.That(DlHbeEvaluator.Dominates(ongoingHighDmg, lossHighDmg), Is.True);

            // 2. 동일 벡터 서로 다른 합법 경로 + 상충 비지배 + 예산 초과 제외 + 슬롯 순서 보존
            var baseA = new DlHbeBudgetCandidate("pA", 1, true, false, new DlHbePerformanceVector(DlHbeOutcomeRank.Ongoing, 10, 1, 4, 2, 75), new DlHbeResourceVector(2, 2), slotPlacementSignature: "S0:A,S1:B");
            var baseATie = new DlHbeBudgetCandidate("pA_slotSwap", 1, true, false, new DlHbePerformanceVector(DlHbeOutcomeRank.Ongoing, 10, 1, 4, 2, 75), new DlHbeResourceVector(2, 2), slotPlacementSignature: "S0:B,S1:A");
            var tradeoff = new DlHbeBudgetCandidate("pTradeoff", 1, true, true, new DlHbePerformanceVector(DlHbeOutcomeRank.Ongoing, 8, 1, 8, 2, 78), new DlHbeResourceVector(2, 2));
            var dominated = new DlHbeBudgetCandidate("pDom", 1, true, false, new DlHbePerformanceVector(DlHbeOutcomeRank.Ongoing, 9, 1, 4, 2, 75), new DlHbeResourceVector(2, 2));
            var overBudget = new DlHbeBudgetCandidate("pOver", 1, true, true, new DlHbePerformanceVector(DlHbeOutcomeRank.Win, 50, 3, 20, 4, 80), new DlHbeResourceVector(4, 2));

            var frontier = DlHbeEvaluator.ComputeParetoFrontier(3, 1, new[] { baseA, baseATie, tradeoff, dominated, overBudget }, isExhaustiveOverAllLegalPaths: true);
            Assert.That(frontier.ExcludedOverBudgetOrIllegalCount, Is.EqualTo(1));
            Assert.That(frontier.Nondominated.Select(c => c.PathId).ToArray(), Is.EquivalentTo(new[] { "pA", "pA_slotSwap", "pTradeoff" }));

            // 3. allow/ban 투자 및 회수 (h=1 선투입 손실 -> h=3 엄격 우위 회수)
            var cands = new[]
            {
                // h=1: ban이 더 적은 비용/더 높은 즉시 피해, allow는 선투자
                new DlHbeBudgetCandidate("ban_h1", 1, true, false, new DlHbePerformanceVector(DlHbeOutcomeRank.Ongoing, 6, 0, 0, 1, 80), new DlHbeResourceVector(1, 1)),
                new DlHbeBudgetCandidate("allow_h1", 1, true, true, new DlHbePerformanceVector(DlHbeOutcomeRank.Ongoing, 4, 0, 2, 1, 80), new DlHbeResourceVector(2, 2)),
                // h=3: allow가 ban을 엄격 지배 -> h_pay = 3
                new DlHbeBudgetCandidate("ban_h3", 3, true, false, new DlHbePerformanceVector(DlHbeOutcomeRank.Ongoing, 14, 1, 0, 1, 72), new DlHbeResourceVector(3, 3)),
                new DlHbeBudgetCandidate("allow_h3", 3, true, true, new DlHbePerformanceVector(DlHbeOutcomeRank.Ongoing, 20, 2, 4, 2, 78), new DlHbeResourceVector(3, 3))
            };
            var bud = DlHbeEvaluator.EvaluateHBudget01("INVEST_CARD", 3, cands, isExhaustiveSearch: false, horizons: new[] { 1, 3, 5 });
            Assert.That(bud.HLoss, Is.EqualTo(1));
            Assert.That(bud.HPay, Is.EqualTo(3));
            Assert.That(bud.PaybackStatus, Is.EqualTo(DlHbePaybackStatus.Recovered));
            Assert.That(bud.IsExhaustiveSearch, Is.False);
        }

        // ---------- V13: 5Gate 매핑 및 정적 평가 vs 실제 승률 분리 ----------

        [Test]
        public void V13_FiveGatesAnd17Formulas_ExactMappingAndStaticSeparation()
        {
            var report = DlHbeEvaluator.EvaluateAllStaticGates(_catalog, _sim);
            Assert.That(report.ContentFingerprint, Is.EqualTo(ExpectedFingerprint));
            Assert.That(report.IsStaticEvaluation, Is.True);
            Assert.That(report.RepresentsActualProductWinRate, Is.False);
            Assert.That(report.FormulaCatalog.Count, Is.EqualTo(17));
            Assert.That(report.FormulaCatalog.Select(f => f.FormulaId).Distinct().Count(), Is.EqualTo(17));
            Assert.That(report.Gates.Count, Is.EqualTo(5));
            Assert.That(report.Gates.Single(g => g.Gate == DlHbeGateId.G1).FormulaIds.Count, Is.EqualTo(2));
            Assert.That(report.Gates.Single(g => g.Gate == DlHbeGateId.G2).FormulaIds.Count, Is.EqualTo(6));
            Assert.That(report.Gates.Single(g => g.Gate == DlHbeGateId.G3).FormulaIds.Count, Is.EqualTo(3));
            Assert.That(report.Gates.Single(g => g.Gate == DlHbeGateId.G4).FormulaIds.Count, Is.EqualTo(5));
            Assert.That(report.Gates.Single(g => g.Gate == DlHbeGateId.G5).FormulaIds.Count, Is.EqualTo(1));
            Assert.That(report.HRun01.Gate5Status, Is.EqualTo(DlHbeGateExecutionStatus.OfficialMeasurementPending));
            Assert.That(report.HRun01.OfficialFullScaleMeasurementCompleted, Is.False);
            Assert.That(report.HRun01.HumanPlaytestCompleted, Is.False);

            // 레거시 B/E/P(c)는 참고 전용 표시 보존
            var bep = DlHbeEvaluator.ComputeLegacyBepReference(_catalog.OfficialCardIds[0], 10.0, 2);
            Assert.That(bep.EfficiencyE.Value, Is.EqualTo(5.0).Within(1e-12));
            Assert.That(bep.Disclaimer, Does.Contain("LEGACY_REFERENCE_ONLY"));

            // 결정적 JSON 직렬화 2회 반복 동일
            string j1 = DlHbeEvaluator.ToCanonicalJson(report);
            string j2 = DlHbeEvaluator.ToCanonicalJson(report);
            Assert.That(j1, Is.EqualTo(j2));
        }

        // ---------- V14 & §27: 실제 시뮬레이터 4클래스 × 3정책 × 복수 고정 시드 통합 검증 ----------

        [Test]
        public void V14_RealSimulatorIntegration_4Classes3PoliciesFixedSeedsCrnAndFixtureSeparation()
        {
            var plan = OfficialSeedPlan.CreateGrid(
                "imp063-real-integration-test",
                new[] { "NEC", "ELE", "BEA", "HOL" },
                new[] { OfficialStrategyPolicyIds.Tempo, OfficialStrategyPolicyIds.Survive, OfficialStrategyPolicyIds.Synergy },
                new[] { 2026L, 2027L },
                OfficialSimScope.UpToFloor,
                maxFloor: 1,
                OfficialSeedSetKind.TestOnly,
                isOfficialSeedSet: false,
                note: "IMP-063 functional integration verification (24 real runs, NOT official 60,000-run balance measurement)");

            var runInputsA = OfficialStatisticsRunner.ExecuteSeedPlan(plan, _sim, recordBoundaryStates: false, measureWallClock: true);
            var runInputsB = OfficialStatisticsRunner.ExecuteSeedPlan(plan, _sim, recordBoundaryStates: false, measureWallClock: true);

            Assert.That(runInputsA.Count, Is.EqualTo(24));

            var reportA = OfficialStatisticsEngine.Evaluate(new OfficialStatisticsEvaluationRequest
            {
                RequestId = "v14-real-a",
                Catalog = _catalog,
                SeedPlan = plan,
                Inputs = runInputsA
            });
            var reportB = OfficialStatisticsEngine.Evaluate(new OfficialStatisticsEvaluationRequest
            {
                RequestId = "v14-real-a",
                Catalog = _catalog,
                SeedPlan = plan,
                Inputs = runInputsB
            });
            Assert.That(reportA.IsOfficialLargeScaleMeasurement, Is.False, "소규모 시험 실행은 자동 파생 규칙상 공식 대규모 측정이 될 수 없다");

            // 모든 24실행이 L01~L03 유효성 통과, 오류/거부/불법/누락/중복 0
            Assert.That(reportA.Population.ExecutedRuns, Is.EqualTo(24));
            Assert.That(reportA.Population.ValidResults, Is.EqualTo(24));
            Assert.That(reportA.Population.Errors, Is.EqualTo(0));
            Assert.That(reportA.Population.IllegalCommands, Is.EqualTo(0));
            Assert.That(reportA.Population.Rejected, Is.EqualTo(0));
            Assert.That(reportA.Population.MissingResults, Is.EqualTo(0));
            Assert.That(reportA.Population.DuplicateResults, Is.EqualTo(0));
            Assert.That(reportA.Population.IsMeasurementValid, Is.True);
            Assert.That(reportA.NaturalBotRunCount, Is.EqualTo(24));
            Assert.That(reportA.PreparedFixtureRunCount, Is.EqualTo(0));
            Assert.That(reportA.ByClass.Count, Is.EqualTo(4));
            Assert.That(reportA.ByPolicy.Count, Is.EqualTo(3));
            Assert.That(reportA.ByClassPolicy.Count, Is.EqualTo(12));

            // 비결정적 wall-clock 제외한 결정적 보고가 반복 실행 간 바이트 단위 완전 일치
            Assert.That(
                OfficialStatisticsEngine.ToCanonicalJson(reportA, includeNonDeterministicMetadata: false),
                Is.EqualTo(OfficialStatisticsEngine.ToCanonicalJson(reportB, includeNonDeterministicMetadata: false)));

            // A/A CRN 재현성: 동일 시드·클래스·정책 차분 0
            var crnAA = OfficialStatisticsEngine.CompareCrnInputs(
                "FinalHp", "ScopedRun", "RunA", "RunB", "A vs A reproducibility",
                runInputsA, runInputsB,
                (inp, val) => inp.Result.FinalHp);
            Assert.That(crnAA.ValidPairCount, Is.EqualTo(24));
            Assert.That(crnAA.MeanDifference.Value, Is.EqualTo(0.0).Within(1e-12));
            Assert.That(crnAA.StandardError.Value, Is.EqualTo(0.0).Within(1e-12));

            // A/B CRN: BOT-TEMPO vs BOT-SURVIVE 동일 (Class, Seed) 8쌍 대응 비교
            var tempoRuns = runInputsA.Where(r => r.Policy.PolicyId == OfficialStrategyPolicyIds.Tempo).ToArray();
            var surviveRuns = runInputsA.Where(r => r.Policy.PolicyId == OfficialStrategyPolicyIds.Survive).ToArray();
            var crnAB = OfficialStatisticsEngine.CompareCrnInputs(
                "FinalHp", "ScopedRun", OfficialStrategyPolicyIds.Tempo, OfficialStrategyPolicyIds.Survive, "Policy comparison",
                tempoRuns, surviveRuns,
                (inp, val) => inp.Result.FinalHp,
                requireSamePolicyId: false);
            Assert.That(crnAB.ValidPairCount, Is.EqualTo(8));
            Assert.That(crnAB.MissingPairCount, Is.EqualTo(0));
            Assert.That(crnAB.IsSeComputable, Is.True);

            // 전체 런 대조군(Imp061aFullRunFixture)은 PreparedTestFixture로 명시 분리되며 공식 자연 봇 측정에서는 자동 제외된다 (PM-F03)
            var fixtureRes = Imp061aFullRunFixture.Victory(_sim, _catalog, 2026L);
            Assert.That(fixtureRes.Outcome, Is.EqualTo(OfficialSimOutcome.Victory));
            var fixtureWrapper = new OfficialValidatedRunInput(
                fixtureRes,
                new OfficialSimRequest { ClassId = "NEC", Seed = 2026L, Scope = OfficialSimScope.FullRun, MaxFloor = 5 },
                new FixtureIdentityPolicy("fixture-sv01", "1.0"),
                _catalog,
                OfficialSeedSetKind.TestOnly,
                isOfficialSeedSet: false,
                sourceKind: OfficialRunSourceKind.PreparedTestFixture);
            var fixtureReport = OfficialStatisticsEngine.Evaluate(new OfficialStatisticsEvaluationRequest
            {
                RequestId = "v14-fixture-sep",
                Catalog = _catalog,
                Inputs = new[] { fixtureWrapper }
            });
            Assert.That(fixtureReport.Population.FixtureExcludedRuns, Is.EqualTo(1));
            Assert.That(fixtureReport.Population.EligibleFullRuns, Is.EqualTo(0), "공식 자연 봇 전용 집계에서 Fixture 승리를 전체 런 분모에 혼입 금지");
            Assert.That(fixtureReport.Population.Wins, Is.EqualTo(0));
            Assert.That(fixtureReport.Population.IsMeasurementValid, Is.False);
            Assert.That(fixtureReport.PreparedFixtureRunCount, Is.EqualTo(1));
            Assert.That(fixtureReport.NaturalBotRunCount, Is.EqualTo(0));
            Assert.That(fixtureReport.IsOfficialLargeScaleMeasurement, Is.False);

            // Gate 5 브리지 연결: 정상 자연 봇 소규모 보고는 OfficialMeasurementPending, Fixture 혼입 무효 보고는 UncomputableOrFailed
            var g5ValidSmall = DlHbeEvaluator.EvaluateHRun01(reportA, crnAB);
            Assert.That(g5ValidSmall.Gate5Status, Is.EqualTo(DlHbeGateExecutionStatus.OfficialMeasurementPending));
            Assert.That(g5ValidSmall.OfficialFullScaleMeasurementCompleted, Is.False);

            var g5InvalidFixture = DlHbeEvaluator.EvaluateHRun01(fixtureReport, crnAB);
            Assert.That(g5InvalidFixture.Gate5Status, Is.EqualTo(DlHbeGateExecutionStatus.UncomputableOrFailed));
            Assert.That(g5InvalidFixture.OfficialFullScaleMeasurementCompleted, Is.False);
        }

        // ---------- V15: 공식 데이터·지문 보호 계약 ----------

        [Test]
        public void V15_ProtectionContracts_OfficialCatalogCountsAndFingerprintUnchanged()
        {
            Assert.That(_catalog.ContentFingerprint, Is.EqualTo(ExpectedFingerprint));
            Assert.That(_catalog.OfficialCardIds.Count, Is.EqualTo(192));
            Assert.That(_catalog.AllyMonsterIds.Count, Is.EqualTo(100));
            Assert.That(_catalog.Combat.Enemies.Count, Is.EqualTo(25));
            Assert.That(_catalog.Combat.Encounters.Count, Is.EqualTo(25));
            Assert.That(_catalog.Combat.BossPatterns.Count, Is.EqualTo(5));
            Assert.That(_catalog.Raw.Schema.RowsOf(SchemaTableNames.RelicDef).Count, Is.EqualTo(16));
            Assert.That(_catalog.Events.Count, Is.EqualTo(8));
            Assert.That(_catalog.NodeBuffIds.Count, Is.EqualTo(3));
            Assert.That(_catalog.MapSlots.Count, Is.EqualTo(45));
        }

        // ---------- V16: 시험 자체 유효성 (9종 의도적 결함 검출 검증) ----------

        [Test]
        public void V16_NegativeFaultInjectionSelfChecks_All9RequiredFaultsDetected()
        {
            var policy = OfficialStrategyPolicies.CreateTempo(_catalog);
            var req = new OfficialSimRequest { ClassId = "NEC", Seed = 2026L, Scope = OfficialSimScope.SingleBattle, MaxFloor = 1 };
            var res = _sim.Run(req, policy);

            // Fault 1: 요청 대조 생략(원본 요청 없음) -> 검출
            Assert.That(OfficialStatisticsEngine.ValidateInput(new OfficialValidatedRunInput(res, (OfficialSimRequest)null, policy, _catalog)).IsAcceptedForOfficialStats, Is.False);

            // Fault 2: 기술적 미완료를 패배로 오집계 -> 실제 엔진은 Defeats=0, TechnicalIncompletions=1로 분리
            var capReq = new OfficialSimRequest { ClassId = "NEC", Seed = 2026L, Scope = OfficialSimScope.FullRun, MaxFloor = 5, MaxRunCommandsSafetyLimit = 1 };
            var capRes = _sim.RunWithTelemetry(capReq, policy, out var capTel);
            var rep2 = OfficialStatisticsEngine.Evaluate(new OfficialStatisticsEvaluationRequest
            {
                Catalog = _catalog,
                Inputs = new[] { new OfficialValidatedRunInput(capRes, capReq, policy, _catalog, telemetry: capTel) }
            });
            Assert.That(rep2.Population.TechnicalIncompletions, Is.EqualTo(1));
            Assert.That(rep2.Population.Defeats, Is.EqualTo(0));

            // Fault 3: 단독 전투 승리를 전체 런 승리로 오집계 -> 실제 엔진은 StandaloneBattles=1, Wins=0
            var bReq = new OfficialBattleSimRequest { ClassId = "NEC", EncounterId = "ENC.F1.N1", RunSeed = 2026L, BattleSeed = 2026 };
            var bRes = _sim.RunBattleWithTelemetry(bReq, policy, out var bTel);
            var rep3 = OfficialStatisticsEngine.Evaluate(new OfficialStatisticsEvaluationRequest
            {
                Catalog = _catalog,
                Inputs = new[] { new OfficialValidatedRunInput(bRes, bReq, policy, _catalog, telemetry: bTel) }
            });
            Assert.That(rep3.Population.StandaloneBattles, Is.EqualTo(1));
            Assert.That(rep3.Population.EligibleFullRuns, Is.EqualTo(0));
            Assert.That(rep3.Population.Wins, Is.EqualTo(0));

            // Fault 4: Wilson 대신 Wald 구간 사용 시 0/10 상한 불일치 검출
            var wilson0 = OfficialStatisticsEngine.ComputeWilson95(0, 10);
            double waldUpper0 = 0.0;
            Assert.That(Math.Abs(wilson0.RawUpper.Value - waldUpper0), Is.GreaterThan(0.25));

            // Fault 5: CRN 대응 순서/시드 오류 시 미대응 누락 쌍 검출
            var reqSeed1 = new OfficialSimRequest { ClassId = "NEC", Seed = 101L, Scope = OfficialSimScope.SingleBattle, MaxFloor = 1 };
            var reqSeed2 = new OfficialSimRequest { ClassId = "NEC", Seed = 102L, Scope = OfficialSimScope.SingleBattle, MaxFloor = 1 };
            var resSeed1 = _sim.RunWithTelemetry(reqSeed1, policy, out var telSeed1);
            var resSeed2 = _sim.RunWithTelemetry(reqSeed2, policy, out var telSeed2);
            var crnMismatch = OfficialStatisticsEngine.CompareCrnInputs(
                "FinalHp", "ScopedRun", "A", "B", "Wrong seed pairing",
                new[] { new OfficialValidatedRunInput(resSeed1, reqSeed1, policy, _catalog, telemetry: telSeed1) },
                new[] { new OfficialValidatedRunInput(resSeed2, reqSeed2, policy, _catalog, telemetry: telSeed2) },
                (i, v) => i.Result.FinalHp);
            Assert.That(crnMismatch.ValidPairCount, Is.EqualTo(0));
            Assert.That(crnMismatch.MissingPairCount, Is.EqualTo(2));

            // Fault 6: TCR-1 검산 생략 시 불일치(Check 2 위반)가 독립 검산으로 검출
            var badAtkBattle = new Tcr1BattleInput(
                0, "ENC.F1.N1", 0, 0,
                Array.Empty<Tcr1DamageRecord>(),
                new[] { new Tcr1EnemyAttackRecord(10, 10, 10, 10, preHp: 20, postHp: 15, preShield: 0, postShield: 0) }); // u3=10 != LostHp=5
            var badTcr1 = OfficialTcr1Engine.EvaluateBattle(badAtkBattle);
            Assert.That(badTcr1.CheckEquation2Passed, Is.False);
            Assert.That(badTcr1.IsValid, Is.False);

            // Fault 7: Pareto 승패 우선 제거 시 ONGOING이 WIN을 지배하는 오류 방지
            var winWeak = new DlHbeBudgetCandidate("w", 1, true, false, new DlHbePerformanceVector(DlHbeOutcomeRank.Win, 0, 0, 0, 0, 1), new DlHbeResourceVector(3, 3));
            var ongStrong = new DlHbeBudgetCandidate("o", 1, true, false, new DlHbePerformanceVector(DlHbeOutcomeRank.Ongoing, 50, 3, 50, 4, 80), new DlHbeResourceVector(0, 0));
            Assert.That(DlHbeEvaluator.Dominates(winWeak, ongStrong), Is.True);
            Assert.That(DlHbeEvaluator.Dominates(ongStrong, winWeak), Is.False);

            // Fault 8: Pareto 7성분 중 어느 1개라도 누락하면 지배 관계가 깨짐 -> 7개 성분 각각 엄격 지배 확인
            var baseC = new DlHbeBudgetCandidate("b", 1, true, false, new DlHbePerformanceVector(DlHbeOutcomeRank.Ongoing, 10, 1, 5, 2, 70), new DlHbeResourceVector(2, 2));
            var betterPerDim = new[]
            {
                new DlHbeBudgetCandidate("d1", 1, true, false, new DlHbePerformanceVector(DlHbeOutcomeRank.Ongoing, 11, 1, 5, 2, 70), new DlHbeResourceVector(2, 2)),
                new DlHbeBudgetCandidate("d2", 1, true, false, new DlHbePerformanceVector(DlHbeOutcomeRank.Ongoing, 10, 2, 5, 2, 70), new DlHbeResourceVector(2, 2)),
                new DlHbeBudgetCandidate("d3", 1, true, false, new DlHbePerformanceVector(DlHbeOutcomeRank.Ongoing, 10, 1, 6, 2, 70), new DlHbeResourceVector(2, 2)),
                new DlHbeBudgetCandidate("d4", 1, true, false, new DlHbePerformanceVector(DlHbeOutcomeRank.Ongoing, 10, 1, 5, 3, 70), new DlHbeResourceVector(2, 2)),
                new DlHbeBudgetCandidate("d5", 1, true, false, new DlHbePerformanceVector(DlHbeOutcomeRank.Ongoing, 10, 1, 5, 2, 71), new DlHbeResourceVector(2, 2)),
                new DlHbeBudgetCandidate("d6", 1, true, false, new DlHbePerformanceVector(DlHbeOutcomeRank.Ongoing, 10, 1, 5, 2, 70), new DlHbeResourceVector(1, 2)),
                new DlHbeBudgetCandidate("d7", 1, true, false, new DlHbePerformanceVector(DlHbeOutcomeRank.Ongoing, 10, 1, 5, 2, 70), new DlHbeResourceVector(2, 1))
            };
            foreach (var cand in betterPerDim)
            {
                Assert.That(DlHbeEvaluator.Dominates(cand, baseC), Is.True, "7성분 중 누락 금지: " + cand.PathId);
                Assert.That(DlHbeEvaluator.Dominates(baseC, cand), Is.False);
            }

            // Fault 9: 정적 DL-HBE 결과를 실제 승률로 표시 금지
            var dlReport = DlHbeEvaluator.EvaluateAllStaticGates(_catalog, _sim);
            Assert.That(dlReport.IsStaticEvaluation, Is.True);
            Assert.That(dlReport.RepresentsActualProductWinRate, Is.False);
        }

        private sealed class FixtureIdentityPolicy : IOfficialSimulationPolicy
        {
            public string PolicyId { get; }
            public string PolicyVersion { get; }
            public FixtureIdentityPolicy(string id, string version) { PolicyId = id; PolicyVersion = version; }
            public void BeginRun(OfficialSimRunContext context) { }
            public void BeginBattle(OfficialSimBattleContext context) { }
            public OfficialSimCommand SelectCommand(OfficialSimState state, IReadOnlyList<OfficialSimCommand> legalCommands) => legalCommands[0];
        }
    }
}
