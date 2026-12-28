using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using DarkLegion.Core;
using DarkLegion.Sim;
using NUnit.Framework;

namespace DarkLegion.Sim.Tests
{
    /// <summary>
    /// IMP-060 (#250) 공식 Core 시뮬레이터 기반·공통 정책·재현성·FV-01·함정·결과 분류·LegacyBotRegression 공식 대체 검증.
    /// Unity 비의존으로 실행되며, 공식 카탈로그(DLCF1)·공식 세션·공식 명령만 사용한다.
    /// </summary>
    [Category("IMP_060")]
    public sealed class Imp060OfficialSimulatorTests
    {
        private const string ExpectedOfficialFingerprint =
            "8a57833b3a778e0e0dae8c2154ee8242ef5b986c3cfb4110d301829e83af863f";

        private static OfficialProductCatalog Official => DesignDataFiles.LoadOfficial();

        // ---------- V01 / V02 / V03: Unity 비의존 공식 카탈로그 및 Core 규칙 재사용 ----------

        [Test]
        public void V01_V02_OfficialCatalog_FingerprintAndCounts_MatchContract()
        {
            var sim = new OfficialCoreSimulator();
            var catalog = sim.Catalog;
            Assert.AreEqual(ExpectedOfficialFingerprint, catalog.ContentFingerprint);
            Assert.AreEqual(192, catalog.OfficialCardIds.Count);
            Assert.AreEqual(16, catalog.Relics.All.Count);
            Assert.AreEqual(45, catalog.MapSlots.Count);
            Assert.AreEqual(4, catalog.Classes.Count);
            CollectionAssert.AreEquivalent(new[] { "NEC", "ELE", "BEA", "HOL" }, catalog.Classes.Keys);
        }

        [TestCase("NEC", "RD17-S01")]
        [TestCase("ELE", "RD17-S02")]
        [TestCase("BEA", "RD17-S03")]
        [TestCase("HOL", "RD17-S04")]
        public void V02_V03_SingleBattle_UsesOfficialCatalogAndCoreRulesOnly(string classId, string expectedStarterRelic)
        {
            var sim = new OfficialCoreSimulator(Official);
            var policy = new MinimalOfficialTestPolicy();
            var result = sim.Run(new OfficialSimRequest
            {
                ClassId = classId,
                Seed = 2026,
                Scope = OfficialSimScope.SingleBattle,
                MaxFloor = 1
            }, policy);

            Assert.AreEqual(ExpectedOfficialFingerprint, result.ContentFingerprint);
            Assert.AreEqual(classId, result.ClassId);
            Assert.AreEqual(0, result.IllegalCommandAttempts);
            Assert.AreNotEqual(OfficialSimOutcome.SimulationError, result.Outcome, result.ErrorDetail);
            Assert.AreNotEqual(OfficialSimOutcome.IllegalCommand, result.Outcome, result.EndReason);
            Assert.That(result.Outcome, Is.EqualTo(OfficialSimOutcome.ScopeCompleted).Or.EqualTo(OfficialSimOutcome.Defeat));
            Assert.AreEqual(1, result.Battles.Count);
            Assert.AreEqual("ENC.F1.N1", result.Battles[0].EncounterId);
            Assert.AreEqual(80, result.FinalMaxHp);
            CollectionAssert.Contains(result.FinalRelicIds, expectedStarterRelic);

            var officialCardSet = new HashSet<string>(Official.OfficialCardIds, StringComparer.Ordinal);
            foreach (string cardId in result.FinalDeckCardIds)
                Assert.IsTrue(officialCardSet.Contains(cardId), "비공식 카드 혼입: " + cardId);
        }

        // ---------- V04 / V05 / V06: 공통 정책 인터페이스·합법 명령 열거·불법 명령 차단 ----------

        [Test]
        public void V04_V05_CommonPolicyInterface_ReceivesReadOnlyStateAndLegalCommandsOnly()
        {
            // 인터페이스 시그니처가 BattleContext/RunState/BattleRandom을 노출하지 않는지 리플렉션으로 계약 고정
            var selectMethod = typeof(IOfficialSimulationPolicy).GetMethod(nameof(IOfficialSimulationPolicy.SelectCommand));
            Assert.IsNotNull(selectMethod);
            var paramTypes = selectMethod.GetParameters().Select(p => p.ParameterType).ToArray();
            CollectionAssert.AreEqual(new[] { typeof(OfficialSimState), typeof(IReadOnlyList<OfficialSimCommand>) }, paramTypes);

            var sim = new OfficialCoreSimulator(Official);
            var adapter = sim.OpenBattle(new OfficialBattleSimRequest
            {
                ClassId = "NEC",
                EncounterId = "ENC.F1.N1",
                RunSeed = 2026,
                BattleSeed = 2026
            });

            var state = adapter.CaptureState();
            var legal = adapter.GetLegalCommands();
            Assert.AreEqual(OfficialSimPhase.Battle, state.Phase);
            Assert.IsNotNull(state.Battle);
            Assert.AreEqual(80, state.Battle.PlayerHp);
            Assert.AreEqual(3, state.Battle.Crystal);
            Assert.AreEqual(5, state.Battle.Hand.Count);
            Assert.IsTrue(legal.Any(c => c.Kind == OfficialSimCommandKind.PlayCard), "합법 카드 사용 명령 존재");
            Assert.IsTrue(legal.Any(c => c.Kind == OfficialSimCommandKind.EndTurn), "합법 턴 종료 명령 존재");
            Assert.IsTrue(legal.Any(c => c.Kind == OfficialSimCommandKind.Forfeit), "합법 포기 명령 존재");
            // 1턴 소환 전에는 공격 가능한 아군이 없으므로 Attack / AutoAttackAll이 합법 명령에 없어야 한다.
            Assert.IsFalse(legal.Any(c => c.Kind == OfficialSimCommandKind.Attack));
            Assert.IsFalse(legal.Any(c => c.Kind == OfficialSimCommandKind.AutoAttackAll));
        }

        [Test]
        public void V06_IllegalCommand_IsBlockedWithZeroStateAndRngChange()
        {
            var sim = new OfficialCoreSimulator(Official);
            var adapter = sim.OpenBattle(new OfficialBattleSimRequest
            {
                ClassId = "NEC",
                EncounterId = "ENC.F1.N1",
                RunSeed = 2026,
                BattleSeed = 2026
            });

            string hashBefore = adapter.ComputeBattleStateHash();
            long rngBefore = adapter.Context.Random.ConsumedCount;
            var legal = adapter.GetLegalCommands();

            // 1. 존재하지 않는 조작 카드 사용 명령
            var forgedPlay = new OfficialSimCommand(
                OfficialSimCommandKind.PlayCard,
                "battle:play:9999:RD15_C_NEC_TP01:-",
                cardInstanceId: 9999,
                cardId: "RD15_C_NEC_TP01");
            var r1 = adapter.TryExecute(forgedPlay, legal, out string d1);
            Assert.AreEqual(OfficialSimOutcome.IllegalCommand, r1, d1);
            Assert.AreEqual(hashBefore, adapter.ComputeBattleStateHash());
            Assert.AreEqual(rngBefore, adapter.Context.Random.ConsumedCount);

            // 2. 공격 불가 상태의 조작 공격 명령
            var forgedAttack = new OfficialSimCommand(
                OfficialSimCommandKind.Attack,
                "battle:attack:FAKE_ALLY->FAKE_ENEMY",
                attackerUnitId: "FAKE_ALLY",
                targetUnitId: "FAKE_ENEMY");
            var r2 = adapter.TryExecute(forgedAttack, legal, out string d2);
            Assert.AreEqual(OfficialSimOutcome.IllegalCommand, r2, d2);
            Assert.AreEqual(hashBefore, adapter.ComputeBattleStateHash());
            Assert.AreEqual(rngBefore, adapter.Context.Random.ConsumedCount);

            // 3. 정책이 null 명령 반환 시 RunBattle이 IllegalCommand로 분리 (Defeat·Victory로 은폐 금지)
            var badPolicy = new ScriptedCommandPolicy("test-null-cmd", new Func<OfficialSimState, IReadOnlyList<OfficialSimCommand>, OfficialSimCommand>[]
            {
                (_, __) => null
            });
            var runRes = sim.RunBattle(new OfficialBattleSimRequest
            {
                ClassId = "NEC",
                EncounterId = "ENC.F1.N1",
                RunSeed = 2026,
                BattleSeed = 2026
            }, badPolicy);
            Assert.AreEqual(OfficialSimOutcome.IllegalCommand, runRes.Outcome);
            Assert.AreEqual("IllegalCommand", runRes.Classification);
            Assert.AreEqual(1, runRes.IllegalCommandAttempts);
            Assert.AreEqual(0, runRes.CommandsExecuted);
        }

        // ---------- V07 / V08 (T05): 시드 재현성 및 실행 간 상태 격리 ----------

        [TestCase("NEC")]
        [TestCase("ELE")]
        [TestCase("BEA")]
        [TestCase("HOL")]
        public void V07_V08_T05_SameInputs_ProduceBitIdenticalResultsAcrossRepeatsAndInterleaving(string classId)
        {
            var simA = new OfficialCoreSimulator(Official);
            var simB = new OfficialCoreSimulator(Official);
            long[] seeds = { 101L, 2026L, 4096L };

            foreach (long seed in seeds)
            {
                var req = new OfficialSimRequest
                {
                    ClassId = classId,
                    Seed = seed,
                    Scope = OfficialSimScope.UpToFloor,
                    MaxFloor = 1
                };
                var first = simA.Run(req, new MinimalOfficialTestPolicy());
                // 실행 간 잔여 상태 오염 여부 확인을 위해 다른 클래스·시드 실행을 사이에 끼운다.
                simA.Run(new OfficialSimRequest
                {
                    ClassId = classId == "NEC" ? "HOL" : "NEC",
                    Seed = seed + 7777,
                    Scope = OfficialSimScope.SingleBattle,
                    MaxFloor = 1
                }, new MinimalOfficialTestPolicy());
                var second = simA.Run(req, new MinimalOfficialTestPolicy());
                var third = simB.Run(req, new MinimalOfficialTestPolicy());

                Assert.AreEqual(first.Outcome, second.Outcome, $"{classId} seed={seed} repeat outcome");
                Assert.AreEqual(first.EndReason, second.EndReason);
                Assert.AreEqual(first.FinalStateHash, second.FinalStateHash);
                Assert.AreEqual(first.FinalStateHash, third.FinalStateHash);
                CollectionAssert.AreEqual(first.CommandTrace, second.CommandTrace);
                CollectionAssert.AreEqual(first.CommandTrace, third.CommandTrace);
                Assert.AreEqual(first.FinalGold, second.FinalGold);
                Assert.AreEqual(first.FinalHp, second.FinalHp);
                Assert.AreEqual(first.NodesCompleted, second.NodesCompleted);
            }
        }

        [Test]
        public void V07_DifferentSeeds_InitializeDistinctOfficialRngStreams()
        {
            var sim = new OfficialCoreSimulator(Official);
            var a = sim.OpenBattle(new OfficialBattleSimRequest { ClassId = "NEC", EncounterId = "ENC.F1.N1", RunSeed = 1001, BattleSeed = 1001 });
            var b = sim.OpenBattle(new OfficialBattleSimRequest { ClassId = "NEC", EncounterId = "ENC.F1.N1", RunSeed = 1002, BattleSeed = 1002 });
            Assert.AreNotEqual(a.Context.Random.NextUInt(), b.Context.Random.NextUInt());
        }

        // ---------- V09 / V15 (FV-01): 공식 자동 공격 vs 수동 공격 동등성 + 멈춤 사유 7종 + Busy ----------

        [Test]
        public void V09_V15_FV01_SimulatorAutoAttack_EqualsManualAttacks_AcrossClassesAndEncounterKinds(
            [Values("NEC", "ELE", "BEA", "HOL")] string classId,
            [Values] OfficialEncounterKind encounterKind)
        {
            var encounters = Official.MapSlots
                .Where(s => !string.IsNullOrEmpty(s.EncounterId))
                .Select(s => s.EncounterId)
                .Distinct(StringComparer.Ordinal)
                .Where(id => Official.Combat.Encounter(id).Kind == encounterKind)
                .OrderBy(id => id, StringComparer.Ordinal)
                .ToArray();
            Assert.IsNotEmpty(encounters);

            var sim = new OfficialCoreSimulator(Official);
            const int sampleSeeds = 50;
            int totalAttacks = 0;

            for (int seed = 1; seed <= sampleSeeds; seed++)
            {
                string encounterId = encounters[seed % encounters.Length];
                var autoAdapter = PrepareAutoAttackAdapter(sim, classId, encounterId, seed);
                var manualAdapter = PrepareAutoAttackAdapter(sim, classId, encounterId, seed);
                Assert.AreEqual(autoAdapter.ComputeBattleStateHash(), manualAdapter.ComputeBattleStateHash(), $"{classId} {encounterId} seed={seed} pre");

                int turnBefore = autoAdapter.Context.Turn;
                var autoRun = autoAdapter.RunAutoAttackAll();
                totalAttacks += autoRun.ExecutedPairs.Count;

                foreach (var (allyId, enemyId) in autoRun.ExecutedPairs)
                {
                    var legal = manualAdapter.GetLegalCommands();
                    var atkCmd = legal.Single(c => c.Kind == OfficialSimCommandKind.Attack
                        && c.AttackerUnitId == allyId && c.TargetUnitId == enemyId);
                    var stepOut = manualAdapter.TryExecute(atkCmd, legal, out string detail);
                    Assert.AreNotEqual(OfficialSimOutcome.IllegalCommand, stepOut, detail);
                    Assert.AreNotEqual(OfficialSimOutcome.SimulationError, stepOut, detail);
                }

                Assert.AreEqual(autoAdapter.ComputeBattleStateHash(), manualAdapter.ComputeBattleStateHash(), $"{classId} {encounterId} seed={seed} post");
                CollectionAssert.AreEqual(NormalizeEvents(autoAdapter.Events), NormalizeEvents(manualAdapter.Events), $"{classId} {encounterId} seed={seed} events");

                if (autoAdapter.Context.Outcome == BattleOutcome.None)
                {
                    Assert.AreEqual(turnBefore, autoRun.TurnAfter, "자동 공격은 턴을 끝내지 않는다");
                    Assert.AreEqual(BattleState.PlayerPhase, autoRun.StateAfter);
                }
            }

            Assert.Greater(totalAttacks, 0, "표본에서 실제 자동 공격 실행이 발생해야 한다");
        }

        [Test]
        public void V09_V15_FV01_AllSevenStopReasonsAndBusy_AreVerifiedThroughSimulatorAdapter()
        {
            var sim = new OfficialCoreSimulator(Official);

            // 1. NoAttacker (전장 아군 없음)
            var noAtk = sim.OpenBattle(new OfficialBattleSimRequest { ClassId = "NEC", EncounterId = "ENC.F1.N1", RunSeed = 10, BattleSeed = 10 });
            var noAtkRes = noAtk.RunAutoAttackAll();
            Assert.AreEqual(AutoAttackStop.NoAttacker, noAtkRes.StopReason);
            Assert.IsEmpty(noAtkRes.ExecutedPairs);

            // 2. StopRequested (중지 콜백: 첫 공격 실행 후 중지, 추가 공격 0)
            var stopReq = PrepareTwoAttackerBattle(sim, seed: 20);
            var stopRes = stopReq.RunAutoAttackAll(stepIndex => stepIndex == 1);
            Assert.AreEqual(AutoAttackStop.StopRequested, stopRes.StopReason);
            Assert.AreEqual(1, stopRes.ExecutedPairs.Count);
            Assert.AreEqual(AutoAttackStop.None, stopReq.Session.NextAutoAttack(null).Stop, "중지 후 아직 남은 공격자가 있다");

            // 3. BattleEnded (자동 공격으로 적 전원 처치)
            var ended = PrepareTwoAttackerBattle(sim, seed: 30);
            foreach (var enemy in ended.Context.Enemies.ToArray()) enemy.CurrentHP = 1;
            var endedRes = ended.RunAutoAttackAll();
            Assert.AreEqual(AutoAttackStop.BattleEnded, endedRes.StopReason);
            Assert.AreEqual(BattleOutcome.Victory, ended.Context.Outcome);

            // 4. NoTarget (공격 가능한 아군은 있으나 적이 모두 비대상 상태)
            var noTarget = PrepareTwoAttackerBattle(sim, seed: 40);
            foreach (var enemy in noTarget.Context.Enemies.ToArray()) enemy.Flags.Untargetable = true;
            var noTargetRes = noTarget.RunAutoAttackAll();
            Assert.AreEqual(AutoAttackStop.NoTarget, noTargetRes.StopReason);

            // 5. AwaitChoice (중간 선택 대기 중 — 사용자 JU에서 요청)
            var awaitChoice = PrepareTwoAttackerBattle(sim, seed: 50);
            awaitChoice.Context.ExecuteJudgment(new JudgmentInputRecord("TestChoice"), ctx =>
            {
                Assert.IsTrue(ctx.RequestChoice<int>(_ => true, (_, __) => { }));
            }, JudgmentInputKind.Player);
            Assert.IsNotNull(awaitChoice.Context.ActiveChoice);
            Assert.AreEqual(AutoAttackStop.AwaitChoice, awaitChoice.RunAutoAttackAll().StopReason);
            Assert.AreEqual(OfficialSimOutcome.AwaitingChoice, awaitChoice.ClassifyCurrentBattleOutcome(out _));

            // 6. EmergencyStopped (큐 비상 중단 -> AutoAttackStop.EmergencyStopped 및 simulation_error)
            var emergency = PrepareTwoAttackerBattle(sim, seed: 60);
            TriggerCoreEmergencyStop(emergency.Context);
            Assert.AreEqual(AutoAttackStop.EmergencyStopped, emergency.RunAutoAttackAll().StopReason);
            Assert.AreEqual(OfficialSimOutcome.SimulationError, emergency.ClassifyCurrentBattleOutcome(out _));

            // 7. SessionClosed (포기/세션 종료 후)
            var closed = PrepareTwoAttackerBattle(sim, seed: 70);
            closed.Session.Close();
            Assert.AreEqual(AutoAttackStop.SessionClosed, closed.RunAutoAttackAll().StopReason);

            // 8. Busy (일시정지)
            var busy = PrepareTwoAttackerBattle(sim, seed: 80);
            busy.Session.Pause();
            Assert.AreEqual(AutoAttackStop.Busy, busy.RunAutoAttackAll().StopReason);
        }

        // ---------- V10 (DC-TRP-12): 함정 설치·한도·발동·자동 공격 상호작용 ----------

        [Test]
        public void V10_DC_TRP_12_TrapInstallLimitFiringAndNoDuplicateFire_UseOfficialCoreRules()
        {
            var sim = new OfficialCoreSimulator(Official);
            var adapter = sim.OpenBattle(new OfficialBattleSimRequest
            {
                ClassId = "BEA",
                EncounterId = "ENC.F1.N1",
                RunSeed = 301,
                BattleSeed = 301
            });

            var ctx = adapter.Context;
            ctx.Player.CurrentCrystal = 9;
            // 공식 함정 카드 4장(공격 시 발동 BEA_TR01 × 3 + 추가 1장)을 손패에 넣어 한도 3 및 발동을 검증한다.
            string[] trapIds = { "RD15_C_BEA_TR01", "RD15_C_BEA_TR01", "RD15_C_COM_TR01", "RD15_C_COM_TR01" };
            var trapCards = new List<RuntimeCard>();
            foreach (string id in trapIds)
            {
                var card = ctx.Cards.Get(id).CreateCard(ctx.Player.Deck.NextInstanceId());
                Assert.IsTrue(ctx.Player.Deck.AddToHand(card), id);
                trapCards.Add(card);
            }

            // 3개까지는 합법 명령으로 열거·설치되고, 1장당 Crystal 1 소비 (RD15_C_BEA_TR01/COM_TR01 비용 확인)
            for (int i = 0; i < TrapZone.Limit; i++)
            {
                var legal = adapter.GetLegalCommands();
                var installCmd = legal.Single(c => c.Kind == OfficialSimCommandKind.PlayCard && c.CardInstanceId == trapCards[i].InstanceId);
                Assert.AreEqual(CardInputType.Trap, installCmd.CardInputType);
                int crystalBefore = ctx.Player.CurrentCrystal;
                int expectedCost = CardPlayer.ResolveCost(ctx, trapCards[i]);
                var outcome = adapter.TryExecute(installCmd, legal, out string detail);
                Assert.AreNotEqual(OfficialSimOutcome.IllegalCommand, outcome, detail);
                Assert.AreEqual(crystalBefore - expectedCost, ctx.Player.CurrentCrystal);
                Assert.AreEqual(i + 1, ctx.Traps.Installed.Count);
            }

            // 한도(3) 도달 후 4번째 함정은 합법 명령에 포함되지 않으며, 강제 시도 시 IllegalCommand + 상태 변화 0
            Assert.IsTrue(ctx.Traps.IsFull);
            var legalAtFull = adapter.GetLegalCommands();
            Assert.IsFalse(legalAtFull.Any(c => c.CardInstanceId == trapCards[3].InstanceId), "한도 3 도달 시 추가 함정 설치는 합법 목록에 없다");
            string hashAtFull = adapter.ComputeBattleStateHash();
            var forgedFourth = new OfficialSimCommand(
                OfficialSimCommandKind.PlayCard,
                "battle:play:" + trapCards[3].InstanceId + ":" + trapCards[3].CardId + ":-",
                cardInstanceId: trapCards[3].InstanceId,
                cardId: trapCards[3].CardId,
                cardInputType: CardInputType.Trap);
            Assert.AreEqual(OfficialSimOutcome.IllegalCommand, adapter.TryExecute(forgedFourth, legalAtFull, out _));
            Assert.AreEqual(hashAtFull, adapter.ComputeBattleStateHash());

            // 턴 종료 → 적 공격 시 설치 순서대로 발동·소모되며 중복 발동 0 (적이 1타에 죽지 않도록 HP를 높여 진행 중 잔여 함정도 확인)
            foreach (var enemy in ctx.Enemies) enemy.CurrentHP = 100;
            var endTurn = legalAtFull.Single(c => c.Kind == OfficialSimCommandKind.EndTurn);
            var afterTurn = adapter.TryExecute(endTurn, legalAtFull, out string endDetail);
            Assert.AreNotEqual(OfficialSimOutcome.SimulationError, afterTurn, endDetail);
            Assert.AreEqual(BattleOutcome.None, ctx.Outcome);
            var (installed, fired) = adapter.CountTrapEvents();
            Assert.AreEqual(3, installed);
            Assert.Greater(fired, 0, "적 행동으로 설치된 함정이 실제 Core 규칙대로 발동해야 한다");
            // 발동된 함정 수만큼 설치 영역에서 제거되어 중복 발동하지 않음
            Assert.AreEqual(3 - fired, ctx.Traps.Installed.Count);
        }

        [Test]
        public void V10_TrapInteractionWithAutoAttack_MatchesManualAttackExactly()
        {
            var sim = new OfficialCoreSimulator(Official);
            OfficialBattleSessionAdapter Setup()
            {
                var a = sim.OpenBattle(new OfficialBattleSimRequest { ClassId = "BEA", EncounterId = "ENC.F1.N2", RunSeed = 310, BattleSeed = 310 });
                GiveAndPlay(a, "RD15_C_BEA_SM01");
                GiveAndPlay(a, "RD15_C_COM_TR03"); // 적 등장(충원) 시 발동 함정
                a.Context.Player.Statuses.Apply(StatusType.Shield, 99, a.Context);
                Assert.IsTrue(a.Session.TryEndTurn());
                // 적 HP를 1로 낮춰 자동 공격 1타에 처치 + 대기 적 충원 + 함정 발동이 연쇄 발생하게 한다.
                foreach (var e in a.Context.Enemies) e.CurrentHP = 1;
                return a;
            }

            var autoAdapter = Setup();
            var manualAdapter = Setup();
            Assert.AreEqual(autoAdapter.ComputeBattleStateHash(), manualAdapter.ComputeBattleStateHash());

            var autoRun = autoAdapter.RunAutoAttackAll();
            Assert.IsNotEmpty(autoRun.ExecutedPairs);
            foreach (var (allyId, enemyId) in autoRun.ExecutedPairs)
            {
                var legal = manualAdapter.GetLegalCommands();
                var cmd = legal.Single(c => c.Kind == OfficialSimCommandKind.Attack && c.AttackerUnitId == allyId && c.TargetUnitId == enemyId);
                manualAdapter.TryExecute(cmd, legal, out _);
            }

            Assert.AreEqual(autoAdapter.ComputeBattleStateHash(), manualAdapter.ComputeBattleStateHash());
            CollectionAssert.AreEqual(NormalizeEvents(autoAdapter.Events), NormalizeEvents(manualAdapter.Events));
            Assert.AreEqual(autoAdapter.CountTrapEvents(), manualAdapter.CountTrapEvents());
        }

        [Test]
        public void V13_T09_OriginalLegacyBotRegressionTests_RemainPreservedUnmodified()
        {
            var runTestsType = typeof(DarkLegion.Tests.EditMode.RunTests);
            string[] t09Methods =
            {
                "FiveFloorQa_CompletesFirstFloorAndEntersSecondFloor",
                "FiveFloorQa_CompletesSecondFloorAndEntersThirdFloor",
                "FiveFloorQa_CompletesThirdFloorAndEntersFourthFloor"
            };
            foreach (string name in t09Methods)
            {
                var mi = runTestsType.GetMethod(name);
                Assert.IsNotNull(mi, "기존 T09 시험이 보존되어야 한다: " + name);
                var cats = mi.GetCustomAttributes(typeof(CategoryAttribute), false).Cast<CategoryAttribute>().Select(a => a.Name).ToArray();
                CollectionAssert.Contains(cats, "LegacyBotRegression", "기존 LegacyBotRegression 분류 보존: " + name);
            }
        }

        // ---------- V11: 결과 및 오류 분류 엄격 분리 ----------

        [Test]
        public void V11_OutcomeClassification_StrictlySeparatesVictoryDefeatForfeitUnfinishedIllegalAndSimulationError()
        {
            var sim = new OfficialCoreSimulator(Official);

            // 1. Forfeit (전투 중 공식 포기 -> Defeat가 아니라 Forfeited)
            var forfeitPolicy = new ScriptedCommandPolicy("test-forfeit", new Func<OfficialSimState, IReadOnlyList<OfficialSimCommand>, OfficialSimCommand>[]
            {
                (_, legal) => legal.Single(c => c.Kind == OfficialSimCommandKind.Forfeit)
            });
            var forfeitRes = sim.RunBattle(new OfficialBattleSimRequest { ClassId = "NEC", EncounterId = "ENC.F1.N1", RunSeed = 500, BattleSeed = 500 }, forfeitPolicy);
            Assert.AreEqual(OfficialSimOutcome.Forfeited, forfeitRes.Outcome, $"{forfeitRes.ErrorCode} | {forfeitRes.ErrorDetail} | {forfeitRes.EndReason}");
            Assert.AreEqual("Forfeited", forfeitRes.Classification);
            Assert.AreNotEqual(OfficialSimOutcome.Defeat, forfeitRes.Outcome);

            // 2. Unfinished (턴 안전 제한 도달 -> 공식 패배로 강제 변환 금지!)
            var passOnlyPolicy = new ScriptedCommandPolicy("test-end-turn-only", Array.Empty<Func<OfficialSimState, IReadOnlyList<OfficialSimCommand>, OfficialSimCommand>>());
            var unfinishedRes = sim.RunBattle(new OfficialBattleSimRequest
            {
                ClassId = "HOL",
                EncounterId = "ENC.F1.N1",
                RunSeed = 501,
                BattleSeed = 501,
                MaxBattleTurnsSafetyLimit = 1
            }, passOnlyPolicy);
            Assert.AreEqual(OfficialSimOutcome.Unfinished, unfinishedRes.Outcome);
            Assert.AreEqual("Unfinished", unfinishedRes.Classification);
            Assert.That(unfinishedRes.EndReason, Does.StartWith("TurnSafetyCap:"));
            Assert.AreNotEqual(OfficialSimOutcome.Defeat, unfinishedRes.Outcome);

            // 3. Defeat (패스만 반복하여 HP 0 공식 규칙 패배)
            var defeatRes = sim.RunBattle(new OfficialBattleSimRequest
            {
                ClassId = "NEC",
                EncounterId = "ENC.F1.N1",
                RunSeed = 502,
                BattleSeed = 502,
                MaxBattleTurnsSafetyLimit = 100
            }, passOnlyPolicy);
            Assert.AreEqual(OfficialSimOutcome.Defeat, defeatRes.Outcome);
            Assert.AreEqual("Defeat", defeatRes.Classification);
            Assert.AreEqual("HPDepleted", defeatRes.EndReason);
            Assert.LessOrEqual(defeatRes.FinalHp, 0);

            // 4. SimulationError (비상 중단 -> simulation_error, 절대 Defeat 아님!)
            var emergencyAdapter = sim.OpenBattle(new OfficialBattleSimRequest { ClassId = "NEC", EncounterId = "ENC.F1.N1", RunSeed = 503, BattleSeed = 503 });
            TriggerCoreEmergencyStop(emergencyAdapter.Context);
            var emergencyOut = emergencyAdapter.ClassifyCurrentBattleOutcome(out string emDetail);
            Assert.AreEqual(OfficialSimOutcome.SimulationError, emergencyOut, emDetail);
            Assert.AreEqual(BattleOutcomeClassification.SimulationError, OfficialCoreSimulator.ClassificationOf(emergencyOut));
            Assert.AreEqual("simulation_error", OfficialCoreSimulator.ClassificationOf(emergencyOut));

            // 5. 정책 예외 -> SimulationError (절대 Defeat로 변환 금지)
            var throwingPolicy = new ScriptedCommandPolicy("test-throw", new Func<OfficialSimState, IReadOnlyList<OfficialSimCommand>, OfficialSimCommand>[]
            {
                (_, __) => throw new InvalidOperationException("simulated policy failure")
            });
            var errRes = sim.RunBattle(new OfficialBattleSimRequest { ClassId = "NEC", EncounterId = "ENC.F1.N1", RunSeed = 504, BattleSeed = 504 }, throwingPolicy);
            Assert.AreEqual(OfficialSimOutcome.SimulationError, errRes.Outcome);
            Assert.AreEqual("simulation_error", errRes.Classification);
            Assert.AreEqual("UNHANDLED_EXCEPTION", errRes.ErrorCode);
        }

        // ---------- V12 / V13 / V14: LegacyBotRegression 공식 대체 회귀 검증 ----------

        /// <summary>
        /// 기존 LegacyBotRegression: SimPolicyTests.NecBot_Seed2026Floor1_StillSkipsShopPurchases 공식 대체.
        /// 공식 1층 확정 전투 골드 40G(RD-21 §16), 상점 무구매(1층에는 상점 없음, 2층 상점도 스킵 옵션 검증), 공식 카드·유물만 사용, 재현성 일치.
        /// </summary>
        [Test]
        public void V12_OfficialReplacement_Floor1ProgressionAndOfficialGold40_NoShopPurchase()
        {
            var sim = new OfficialCoreSimulator(Official);
            var req = new OfficialSimRequest
            {
                ClassId = "NEC",
                Seed = 2026,
                Scope = OfficialSimScope.UpToFloor,
                MaxFloor = 1
            };
            var first = sim.Run(req, new MinimalOfficialTestPolicy(skipShopPurchases: true));
            var second = sim.Run(req, new MinimalOfficialTestPolicy(skipShopPurchases: true));

            Assert.AreEqual(first.FinalStateHash, second.FinalStateHash);
            Assert.AreEqual(0, first.IllegalCommandAttempts);
            Assert.AreNotEqual(OfficialSimOutcome.SimulationError, first.Outcome, first.ErrorDetail);
            Assert.AreEqual(OfficialSimOutcome.ScopeCompleted, first.Outcome, first.EndReason);
            Assert.AreEqual("F2-N1", first.FinalNodeId);
            Assert.AreEqual(9, first.NodesCompleted);
            CollectionAssert.Contains(first.ClearedFloors, 1);
            // 공식 1층 확정 전투 골드: 일반 8G × 3 + 정예 16G = 40G (레거시 74G 아님)
            Assert.AreEqual(40, first.FinalGold);
            CollectionAssert.Contains(first.FinalRelicIds, "RD17-S01");
            Assert.GreaterOrEqual(first.FinalRelicIds.Count, 3, "시작 유물 1 + 1층 정예 1 + 1층 보스 1");
        }

        /// <summary>
        /// 기존 LegacyBotRegression: SimPolicyTests.SaveFailed_Seed2389_IsLethalEventNotASaveBug 공식 대체.
        /// HOL 시드 2389 공식 런에서 저장 오류(SaveFailed / SimulationError) 없이 공식 규칙 결과로 종결됨을 검증한다.
        /// </summary>
        [Test]
        public void V12_OfficialReplacement_HolSeed2389_TerminatesWithoutSaveOrSimulationError()
        {
            var sim = new OfficialCoreSimulator(Official);
            var first = sim.Run(new OfficialSimRequest
            {
                ClassId = "HOL",
                Seed = 2389,
                Scope = OfficialSimScope.FullRun,
                MaxFloor = 5
            }, new MinimalOfficialTestPolicy(skipShopPurchases: true));
            var second = sim.Run(new OfficialSimRequest
            {
                ClassId = "HOL",
                Seed = 2389,
                Scope = OfficialSimScope.FullRun,
                MaxFloor = 5
            }, new MinimalOfficialTestPolicy(skipShopPurchases: true));

            Assert.AreEqual(first.FinalStateHash, second.FinalStateHash);
            Assert.AreEqual(0, first.IllegalCommandAttempts);
            Assert.AreNotEqual(OfficialSimOutcome.SimulationError, first.Outcome, first.ErrorDetail);
            Assert.AreNotEqual(OfficialSimOutcome.IllegalCommand, first.Outcome, first.EndReason);
            Assert.That(first.Outcome, Is.EqualTo(OfficialSimOutcome.Defeat).Or.EqualTo(OfficialSimOutcome.Victory));
            if (first.Outcome == OfficialSimOutcome.Defeat)
            {
                Assert.AreEqual("HPDepleted", first.EndReason);
                Assert.LessOrEqual(first.FinalHp, 0);
            }
            TestContext.WriteLine($"HOL seed=2389 official: outcome={first.Outcome} reason={first.EndReason} floor={first.FloorReached} nodes={first.NodesCompleted} next={first.FinalNodeId} hp={first.FinalHp}");
        }

        /// <summary>
        /// 기존 LegacyBotRegression: RunTests.FiveFloorQa_* 3건의 공식 1~3층 진행·규칙·오류 분리 검증.
        /// (최소 시험 정책의 실제 공식 진행 결과를 강제 승리 없이 관측하며, 자연 진행 다층 완주 검증 책임은 #251/#254에 보존한다.)
        /// </summary>
        [TestCase("NEC", 2026L, 2)]
        [TestCase("NEC", 2L, 3)]
        public void V12_OfficialReplacement_MultiFloorRun_UsesOfficialMapAndCatalogWithZeroErrors(string classId, long seed, int maxFloor)
        {
            // 공식 5층 맵에는 레거시 Sanctuary(융합 성소)가 없다 (RD-12 U12-17)
            Assert.IsFalse(Official.MapSlots.Any(s => string.Equals(s.Kind, "Sanctuary", StringComparison.OrdinalIgnoreCase)));

            var sim = new OfficialCoreSimulator(Official);
            var req = new OfficialSimRequest
            {
                ClassId = classId,
                Seed = seed,
                Scope = OfficialSimScope.UpToFloor,
                MaxFloor = maxFloor
            };
            var first = sim.Run(req, new MinimalOfficialTestPolicy(skipShopPurchases: false));
            var second = sim.Run(req, new MinimalOfficialTestPolicy(skipShopPurchases: false));

            Assert.AreEqual(first.FinalStateHash, second.FinalStateHash);
            Assert.AreEqual(0, first.IllegalCommandAttempts);
            Assert.AreNotEqual(OfficialSimOutcome.SimulationError, first.Outcome, first.ErrorDetail);
            Assert.AreNotEqual(OfficialSimOutcome.IllegalCommand, first.Outcome, first.EndReason);
            Assert.That(first.Outcome, Is.EqualTo(OfficialSimOutcome.ScopeCompleted).Or.EqualTo(OfficialSimOutcome.Defeat));
            Assert.GreaterOrEqual(first.NodesCompleted, 1);
            TestContext.WriteLine($"Official {classId} seed={seed} targetF={maxFloor}: outcome={first.Outcome} reason={first.EndReason} reachedF={first.FloorReached} nodes={first.NodesCompleted} next={first.FinalNodeId} hp={first.FinalHp} gold={first.FinalGold} cleared=[{string.Join(",", first.ClearedFloors)}]");
        }

        // ---------- Helpers ----------

        private static OfficialBattleSessionAdapter PrepareAutoAttackAdapter(OfficialCoreSimulator sim, string classId, string encounterId, int seed)
        {
            var adapter = sim.OpenBattle(new OfficialBattleSimRequest
            {
                ClassId = classId,
                EncounterId = encounterId,
                RunSeed = 4401 + seed,
                BattleSeed = seed
            });
            var pick = new Random(seed);
            var ctx = adapter.Context;
            var pool = Official.Cards.Ids
                .Where(id => id.StartsWith("RD15_C_" + classId + "_NM", StringComparison.Ordinal) || id.StartsWith("RD15_C_G", StringComparison.Ordinal))
                .Where(id => Official.Cards.Get(id).Type == CardType.Monster)
                .OrderBy(id => id, StringComparer.Ordinal)
                .ToArray();

            int allies = 1 + pick.Next(3);
            for (int i = 0; i < allies; i++)
                GiveAndPlay(adapter, pool[pick.Next(pool.Length)]);

            // 함정 상호작용 포함
            if (pick.Next(2) == 0) GiveAndPlay(adapter, "RD15_C_COM_TR03");
            ctx.Player.Statuses.Apply(StatusType.Shield, 99, ctx);
            Assert.IsTrue(adapter.Session.TryEndTurn());

            foreach (var ally in ctx.Allies.Where(a => !a.IsDead).ToArray())
            {
                if (pick.Next(4) == 0) ally.CurrentHP = 1;
                if (pick.Next(5) == 0) ally.Statuses.Apply(StatusType.Bind, 1, ctx);
                if (pick.Next(6) == 0) ally.BonusAttacksThisTurn += 1;
            }
            foreach (var enemy in ctx.Enemies.Where(e => !e.IsDead).ToArray())
            {
                if (pick.Next(3) == 0) enemy.CurrentHP = Math.Min(enemy.CurrentHP, 1 + pick.Next(5));
                if (pick.Next(5) == 0) enemy.Statuses.Apply(StatusType.Taunt, 1, ctx);
            }
            return adapter;
        }

        private static OfficialBattleSessionAdapter PrepareTwoAttackerBattle(OfficialCoreSimulator sim, int seed)
        {
            var adapter = sim.OpenBattle(new OfficialBattleSimRequest
            {
                ClassId = "NEC",
                EncounterId = "ENC.F1.N1",
                RunSeed = 9000 + seed,
                BattleSeed = seed
            });
            GiveAndPlay(adapter, "RD15_C_NEC_SM01");
            GiveAndPlay(adapter, "RD15_C_NEC_SM01");
            adapter.Context.Player.Statuses.Apply(StatusType.Shield, 99, adapter.Context);
            Assert.IsTrue(adapter.Session.TryEndTurn());
            return adapter;
        }

        private static void GiveAndPlay(OfficialBattleSessionAdapter adapter, string cardId)
        {
            var ctx = adapter.Context;
            var card = ctx.Cards.Get(cardId).CreateCard(ctx.Player.Deck.NextInstanceId());
            if (!ctx.Player.Deck.AddToHand(card)) return;
            ctx.Player.CurrentCrystal = 9;
            var flow = adapter.Session.BeginCard(card.InstanceId);
            if (flow == null) return;
            if (flow.Step == CardInputStep.Enemy)
            {
                var enemy = ctx.Enemies.FirstOrDefault(e => !e.IsDead);
                if (enemy != null) flow.Pick(enemy.UnitId);
            }
            if (flow.Step == CardInputStep.Confirm && flow.Ready) adapter.Session.TryPlay(flow);
        }

        private static void TriggerCoreEmergencyStop(BattleContext ctx)
        {
            // Core의 실제 큐 실행 예산 초과(BattleLimits.MaxExecutePerProcess)로 공식 비상 중단을 유발한다.
            BattleAction loop = null;
            loop = new EffectAction(BattleActionType.Trigger, "TestInfiniteTrigger", c => c.Queue.EnqueueTrigger(loop));
            ctx.Queue.EnqueueMain(loop);
            ctx.Queue.Process();
            ctx.EvaluateOutcome();
        }

        private static string[] NormalizeEvents(RecordingBattleEventSink sink) =>
            sink.SnapshotBatches()
                .SelectMany(b => b.Events)
                .Select(e => Regex.Replace(
                    string.Join(" ", e.Sequence, e.CauseSequence, e.Kind, e.Source, e.ActorEntityId, e.TargetEntityId, e.DeltaValue, e.AfterValue, e.DetailCode, e.ResolutionReason),
                    "BATTLE-[0-9a-f]{32}", "BATTLE"))
                .ToArray();
    }
}
