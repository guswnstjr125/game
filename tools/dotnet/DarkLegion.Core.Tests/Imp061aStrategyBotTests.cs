using System;
using System.Collections.Generic;
using System.Linq;
using DarkLegion.Core;
using DarkLegion.Sim;
using NUnit.Framework;

namespace DarkLegion.Core.Tests
{
    /// <summary>
    /// IMP-061A (#251, 흡수 승계 #252 IMP-061B / #253 IMP-061C) 집중 검증 시험 세트.
    /// 필수 시험 유형 T01·T02·T05·T12(및 원격 CI T14)와 V01~V15 계약을 독립적으로 검증한다.
    /// 기존 IMP-060 시험과 LegacyBotRegression(원시 FAIL 4 + PASS 1)을 변경하지 않는다.
    /// </summary>
    [TestFixture]
    [Category("IMP_061A")]
    public sealed class Imp061aStrategyBotTests
    {
        private const string ExpectedOfficialFingerprint = "fd181d9bdb3b74f484e44b53bf1b7a75fc44229db3be73a92ce3638597d5884b";
        private const string OfficialCrusadePressureId = "FD.CRUSADE_PRESSURE";
        private static readonly string[] AllClasses = { "NEC", "ELE", "BEA", "HOL" };
        private static readonly long[] ReproSeeds = { 2026L, 2027L, 2028L };

        private OfficialProductCatalog _catalog;
        private OfficialCoreSimulator _simulator;

        [OneTimeSetUp]
        public void OneTimeSetUp()
        {
            _catalog = DesignDataFiles.LoadOfficial();
            _simulator = new OfficialCoreSimulator(_catalog);
        }

        // =========================================================================
        // V01 — 정책 독립성 (T02 / T12)
        // =========================================================================

        [Test]
        public void V01_ThreePolicies_IndependentCreationDistinctIdsAndNoCrossRunContamination()
        {
            var tempoA = OfficialStrategyPolicies.Create(OfficialStrategyPolicyIds.Tempo, _catalog);
            var surviveA = OfficialStrategyPolicies.Create(OfficialStrategyPolicyIds.Survive, _catalog);
            var synergyA = OfficialStrategyPolicies.Create(OfficialStrategyPolicyIds.Synergy, _catalog);

            Assert.That(tempoA.PolicyId, Is.EqualTo("BOT-TEMPO"));
            Assert.That(surviveA.PolicyId, Is.EqualTo("BOT-SURVIVE"));
            Assert.That(synergyA.PolicyId, Is.EqualTo("BOT-SYNERGY"));
            Assert.That(tempoA.GetType(), Is.Not.EqualTo(surviveA.GetType()));
            Assert.That(surviveA.GetType(), Is.Not.EqualTo(synergyA.GetType()));
            Assert.That(tempoA.GetType(), Is.Not.EqualTo(synergyA.GetType()));
            Assert.That(OfficialStrategyPolicies.Create(OfficialStrategyPolicyIds.Tempo, _catalog), Is.Not.SameAs(tempoA));

            // 실행 순서 A: TEMPO -> SURVIVE -> SYNERGY (중간 상태 및 이벤트 완전 비교 포함)
            var req = new OfficialSimRequest { ClassId = "ELE", Seed = 2026L, Scope = OfficialSimScope.UpToFloor, MaxFloor = 1, RecordBoundaryStates = true };
            var rTempo1 = _simulator.Run(req, tempoA);
            var rSurvive1 = _simulator.Run(req, surviveA);
            var rSynergy1 = _simulator.Run(req, synergyA);

            // 실행 순서 B (역순 + 동일 인스턴스 재실행 + 신규 인스턴스): 공유 가변 상태·오염 0 확인
            var rSynergy2 = _simulator.Run(req, OfficialStrategyPolicies.CreateSynergy(_catalog));
            var rSurvive2 = _simulator.Run(req, surviveA);
            var rTempo2 = _simulator.Run(req, tempoA);

            AssertRunIdentical(rTempo1, rTempo2, "V01 BOT-TEMPO order independence");
            AssertRunIdentical(rSurvive1, rSurvive2, "V01 BOT-SURVIVE order independence");
            AssertRunIdentical(rSynergy1, rSynergy2, "V01 BOT-SYNERGY order independence");
        }

        // =========================================================================
        // V02 — 합법 명령 제한 (T02 / T12)
        // =========================================================================

        [Test]
        public void V02_AllPolicies_SelectOnlyAuthoritativeLegalCommands_ZeroIllegalAttempts()
        {
            foreach (string cls in AllClasses)
            {
                foreach (string policyId in OfficialStrategyPolicyIds.All)
                {
                    var wrapped = new LegalAuditPolicyWrapper(OfficialStrategyPolicies.Create(policyId, _catalog));
                    var res = _simulator.Run(new OfficialSimRequest
                    {
                        ClassId = cls,
                        Seed = 2026L,
                        Scope = OfficialSimScope.UpToFloor,
                        MaxFloor = 1
                    }, wrapped);

                    Assert.That(wrapped.TotalDecisions, Is.GreaterThan(0), $"{cls}/{policyId} 결정 횟수");
                    Assert.That(wrapped.NonLegalSelections, Is.EqualTo(0), $"{cls}/{policyId} 비합법 명령 선택 0");
                    Assert.That(res.IllegalCommandAttempts, Is.EqualTo(0), $"{cls}/{policyId} Core 불법 명령 시도 0");
                    Assert.That(res.Outcome, Is.Not.EqualTo(OfficialSimOutcome.IllegalCommand), $"{cls}/{policyId}");
                    Assert.That(res.Outcome, Is.Not.EqualTo(OfficialSimOutcome.SimulationError), $"{cls}/{policyId}: {res.ErrorCode} {res.ErrorDetail}");
                }
            }
        }

        // =========================================================================
        // V03 — BOT-TEMPO (T02)
        // =========================================================================

        [Test]
        public void V03_BotTempo_PrioritizesLethalAttackAndOffensiveCardsOverPureDefense()
        {
            var adapter = _simulator.OpenBattle(new OfficialBattleSimRequest
            {
                ClassId = "NEC",
                EncounterId = "ENC.F1.N1",
                RunSeed = 2026L,
                BattleSeed = 2026
            });
            var ctx = adapter.Context;
            ctx.Player.CurrentCrystal = 3;
            SetExactHand(ctx, new[] { "RD15_C_COM_SS02", "RD15_C_COM_SS01" }, 9001);
            // 적 HP를 2로 낮춰 견제(기본 피해 3)로 즉시 처치 가능하게 구성(격리 단위 시험 fixture)
            var enemy = ctx.Enemies.First(e => !e.IsDead);
            enemy.CurrentHP = 2;

            var state = adapter.CaptureState();
            var legal = adapter.GetLegalCommands();
            var tempo = OfficialStrategyPolicies.CreateTempo(_catalog);

            var chosen = tempo.SelectCommand(state, legal);
            Assert.That(chosen, Is.Not.Null);
            Assert.That(chosen.Kind, Is.EqualTo(OfficialSimCommandKind.PlayCard));
            Assert.That(chosen.CardId, Is.EqualTo("RD15_C_COM_SS01"), "BOT-TEMPO는 즉시 처치 가능한 공격 카드를 순수 Shield보다 우선해야 한다.");

            var execOutcome = adapter.TryExecute(chosen, legal, out string detail);
            Assert.That(execOutcome, Is.Not.EqualTo(OfficialSimOutcome.IllegalCommand), detail);
            Assert.That(execOutcome, Is.Not.EqualTo(OfficialSimOutcome.SimulationError), detail);
        }

        [Test]
        public void V03_BotTempo_PrefersAttackBuffAtHealthyRestAndAvoidsLethalConfirm()
        {
            var tempo = OfficialStrategyPolicies.CreateTempo(_catalog);
            var (_, restCommands, restState) = CreateRestNodeFixture("NEC", 2026L, hp: 72, withFloorDebuff: false);

            var chosen = tempo.SelectCommand(restState, restCommands);
            Assert.That(chosen.Kind, Is.EqualTo(OfficialSimCommandKind.RestAcquireBuff));
            Assert.That(chosen.TargetId, Is.EqualTo(NodeBuffIds.AllyAtk), "HP가 충분할 때 BOT-TEMPO는 아군 ATK 버프를 우선해야 한다.");

            // 치명 이벤트 확인 단계에서 자해 패배를 회피해야 한다.
            var lethalLegal = new[]
            {
                new OfficialSimCommand(OfficialSimCommandKind.EventConfirmLethal, "event:confirm_lethal:1", generation: 1),
                new OfficialSimCommand(OfficialSimCommandKind.EventCancelLethal, "event:cancel_lethal"),
                new OfficialSimCommand(OfficialSimCommandKind.Forfeit, "run:forfeit")
            };
            var lethalState = new OfficialSimState(
                OfficialSimPhase.EventLethalConfirm, "NEC", 2026L, _catalog.ContentFingerprint,
                1, 3, "F1-N3", NodeKind.Event, 8, 80, 20, RunOutcome.InProgress,
                Array.Empty<OfficialSimCardView>(), Array.Empty<string>(), Array.Empty<string>(), Array.Empty<int>());
            Assert.That(tempo.SelectCommand(lethalState, lethalLegal).Kind, Is.EqualTo(OfficialSimCommandKind.EventCancelLethal));
        }

        // =========================================================================
        // V04 — BOT-SURVIVE 및 휴식 3기능 공식 계약 (T02 / T01)
        // =========================================================================

        [Test]
        public void V04_BotSurvive_PrioritizesShieldDefenseUnderThreat()
        {
            var adapter = _simulator.OpenBattle(new OfficialBattleSimRequest
            {
                ClassId = "NEC",
                EncounterId = "ENC.F1.N1",
                RunSeed = 2026L,
                BattleSeed = 2026
            });
            var ctx = adapter.Context;
            ctx.Player.CurrentCrystal = 1;
            ctx.Player.CurrentHP = 32;
            var ally = SpawnTestAlly(ctx, _catalog.Cards.Get("RD15_C_NEC_SM01"), SlotPosition.Front);
            ally.CurrentHP = 3;
            SetExactHand(ctx, new[] { "RD15_C_COM_SS01", "RD15_C_COM_SS02" }, 9101); // 견제 + 엄폐

            var state = adapter.CaptureState();
            var legal = adapter.GetLegalCommands();
            var survive = OfficialStrategyPolicies.CreateSurvive(_catalog);

            var chosen = survive.SelectCommand(state, legal);
            Assert.That(chosen.Kind, Is.EqualTo(OfficialSimCommandKind.PlayCard));
            Assert.That(chosen.CardId, Is.EqualTo("RD15_C_COM_SS02"), "위협 상황에서 BOT-SURVIVE는 아군 보호 Shield(엄폐)를 우선해야 한다.");

            var outcome = adapter.TryExecute(chosen, legal, out string detail);
            Assert.That(outcome, Is.Not.EqualTo(OfficialSimOutcome.IllegalCommand), detail);
            Assert.That(outcome, Is.Not.EqualTo(OfficialSimOutcome.SimulationError), detail);
            Assert.That(ally.Shield, Is.GreaterThanOrEqualTo(4));
        }

        [Test]
        public void V04_BotSurvive_RestThreeFunctions_LegalDisabledAndExecutionContract()
        {
            var survive = OfficialStrategyPolicies.CreateSurvive(_catalog);

            // (1) 기능 ① 플레이어 회복 — 부상(HP 45/80) 상태에서 합법 선택 및 실제 회복(+24 -> 69/80) 검증
            {
                var (cp, legal, state) = CreateRestNodeFixture("NEC", 2026L, hp: 45, withFloorDebuff: false);
                Assert.That(state.Rest.CanHeal, Is.True);
                Assert.That(state.Rest.HealActual, Is.EqualTo(24));
                Assert.That(legal.Any(c => c.Kind == OfficialSimCommandKind.RestHeal), Is.True);
                Assert.That(legal.Any(c => c.Kind == OfficialSimCommandKind.RestPurifyDebuff), Is.False, "층 디버프 없을 때 정화 비활성");

                var chosen = survive.SelectCommand(state, legal);
                Assert.That(chosen.Kind, Is.EqualTo(OfficialSimCommandKind.RestHeal));

                var status = cp.TryRestHeal(out var healRes);
                Assert.That(status, Is.EqualTo(OfficialCheckpointStatus.Ok));
                Assert.That(healRes.Actual, Is.EqualTo(24));
                Assert.That(cp.Run.CurrentHp, Is.EqualTo(69));
                // 중복 휴식 금지 확인
                Assert.That(cp.TryRestAcquireBuff(NodeBuffIds.PlayerShield, out _), Is.Not.EqualTo(OfficialCheckpointStatus.Ok));
            }

            // (2) 기능 ② 공통 버프 후보 중 하나 획득 — 만피(80/80, 디버프 없음)에서 회복·정화 모두 비활성, NB.PLAYER_SHIELD 선택
            {
                var (cp, legal, state) = CreateRestNodeFixture("NEC", 2026L, hp: 80, withFloorDebuff: false);
                Assert.That(state.Rest.CanHeal, Is.False, "만피에서 회복 비활성(U11-6)");
                Assert.That(legal.Any(c => c.Kind == OfficialSimCommandKind.RestHeal), Is.False);
                Assert.That(legal.Any(c => c.Kind == OfficialSimCommandKind.RestPurifyDebuff), Is.False);
                Assert.That(legal.Count(c => c.Kind == OfficialSimCommandKind.RestAcquireBuff), Is.EqualTo(3));

                var chosen = survive.SelectCommand(state, legal);
                Assert.That(chosen.Kind, Is.EqualTo(OfficialSimCommandKind.RestAcquireBuff));
                Assert.That(chosen.TargetId, Is.EqualTo(NodeBuffIds.PlayerShield));

                var status = cp.TryRestAcquireBuff(chosen.TargetId, out var buffRes);
                Assert.That(status, Is.EqualTo(OfficialCheckpointStatus.Ok));
                Assert.That(buffRes.BuffDefinitionId, Is.EqualTo(NodeBuffIds.PlayerShield));
            }

            // (3) 기능 ③ 층 지속형 디버프 정화 — 안정 HP(76/80) + 층 디버프 존재 시 정화 우선 선택 및 실제 제거
            {
                var (cp, legal, state) = CreateRestNodeFixture("NEC", 2026L, hp: 76, withFloorDebuff: true);
                Assert.That(state.Rest.PurifiableDebuffSequences.Count, Is.EqualTo(1));
                Assert.That(legal.Any(c => c.Kind == OfficialSimCommandKind.RestPurifyDebuff), Is.True);

                var chosen = survive.SelectCommand(state, legal);
                Assert.That(chosen.Kind, Is.EqualTo(OfficialSimCommandKind.RestPurifyDebuff));

                var status = cp.TryRestPurifyFloorDebuff(chosen.ChoiceIndex.Value, out var purifyRes);
                Assert.That(status, Is.EqualTo(OfficialCheckpointStatus.Ok));
                Assert.That(purifyRes.PurifiedDefinitionId, Is.EqualTo(OfficialCrusadePressureId));
                Assert.That(OfficialRestFlow.PurifiableDebuffs(cp.Run).Count, Is.EqualTo(0));
            }

            // (4) 위급 HP(20/80) + 층 디버프 동시 존재 시 BOT-SURVIVE는 사망 방지를 위해 회복을 정화보다 우선한다.
            {
                var (_, legal, state) = CreateRestNodeFixture("NEC", 2026L, hp: 20, withFloorDebuff: true);
                var chosen = survive.SelectCommand(state, legal);
                Assert.That(chosen.Kind, Is.EqualTo(OfficialSimCommandKind.RestHeal));
            }

            // (5) 저주 카드는 휴식 정화 대상이 아님을 확인 (RD-10 D04)
            {
                var (_, legal, state) = CreateRestNodeFixture("NEC", 2026L, hp: 80, withFloorDebuff: false, addCurseToDeck: true);
                Assert.That(state.Rest.PurifiableDebuffSequences.Count, Is.EqualTo(0));
                Assert.That(legal.Any(c => c.Kind == OfficialSimCommandKind.RestPurifyDebuff), Is.False);
                var chosen = survive.SelectCommand(state, legal);
                Assert.That(chosen.Kind, Is.EqualTo(OfficialSimCommandKind.RestAcquireBuff));
            }
        }

        // =========================================================================
        // V05 — BOT-SYNERGY NEC 공식 희생 명령 (T02 / T01)
        // =========================================================================

        [Test]
        public void V05_BotSynergy_Nec_EvaluatesAndExecutesOfficialSacrificeTargetingToken()
        {
            var adapter = _simulator.OpenBattle(new OfficialBattleSimRequest
            {
                ClassId = "NEC",
                EncounterId = "ENC.F1.N1",
                RunSeed = 2026L,
                BattleSeed = 2026
            });
            var ctx = adapter.Context;
            ctx.Player.CurrentCrystal = 3;
            var coreAlly = SpawnTestAlly(ctx, _catalog.Cards.Get("RD15_C_NEC_TP01"), SlotPosition.Front);
            var tokenAlly = SpawnTestToken(ctx, "RD15_M_NEC_TK01", SlotPosition.Middle);

            SetExactHand(ctx, new[] { "RD15_C_COM_SS01", "RD15_C_NEC_GK01" }, 9201); // 견제 + 영혼 추출(Sacrifice)

            var state = adapter.CaptureState();
            var legal = adapter.GetLegalCommands();
            Assert.That(legal.Any(c => c.Kind == OfficialSimCommandKind.PlayCard && c.CardId == "RD15_C_NEC_GK01"), Is.True);

            var synergy = OfficialStrategyPolicies.CreateSynergy(_catalog);
            var chosen = synergy.SelectCommand(state, legal);

            Assert.That(chosen.Kind, Is.EqualTo(OfficialSimCommandKind.PlayCard));
            Assert.That(chosen.CardId, Is.EqualTo("RD15_C_NEC_GK01"), "BOT-SYNERGY NEC는 공식 희생 카드를 우선 평가해야 한다.");
            Assert.That(chosen.PickKeys, Contains.Item(tokenAlly.UnitId), "핵심 몬스터가 아닌 토큰을 희생 대상으로 선택해야 한다.");
            Assert.That(chosen.PickKeys, Does.Not.Contain(coreAlly.UnitId));

            var outcome = adapter.TryExecute(chosen, legal, out string detail);
            Assert.That(outcome, Is.Not.EqualTo(OfficialSimOutcome.IllegalCommand), detail);
            Assert.That(outcome, Is.Not.EqualTo(OfficialSimOutcome.SimulationError), detail);
            Assert.That(tokenAlly.IsDead, Is.True);
            Assert.That(coreAlly.IsDead, Is.False);
        }

        // =========================================================================
        // V06 — BOT-SYNERGY ELE 공식 융합 명령 (T02 / T01)
        // =========================================================================

        [Test]
        public void V06_BotSynergy_Ele_EvaluatesAndExecutesOfficialFusionCommand()
        {
            var adapter = _simulator.OpenBattle(new OfficialBattleSimRequest
            {
                ClassId = "ELE",
                EncounterId = "ENC.F1.N1",
                RunSeed = 2026L,
                BattleSeed = 2026
            });
            var ctx = adapter.Context;
            ctx.Player.CurrentCrystal = 3;

            // FUS.ELE.01 (마그마 정령) 재료 2기를 공식 BattleScreenSession 경유로 손패에서 합법 소환하여 OwnerDeck·CardZone.OnField 계약을 충족한다.
            ctx.Player.CurrentCrystal = 10;
            SetExactHand(ctx, new[] { "RD15_C_ELE_NM10", "RD15_C_ELE_NM09" }, 9290);
            foreach (string matCardId in new[] { "RD15_C_ELE_NM10", "RD15_C_ELE_NM09" })
            {
                var summonLegal = adapter.GetLegalCommands();
                var summonCmd = summonLegal.First(c => c.Kind == OfficialSimCommandKind.PlayCard && c.CardId == matCardId);
                var summonOutcome = adapter.TryExecute(summonCmd, summonLegal, out string summonDetail);
                Assert.That(summonOutcome, Is.Not.EqualTo(OfficialSimOutcome.IllegalCommand), summonDetail);
                Assert.That(summonOutcome, Is.Not.EqualTo(OfficialSimOutcome.SimulationError), summonDetail);
            }
            ctx.Player.CurrentCrystal = 3;

            var fusionCardDef = _catalog.Cards.Ids
                .Select(id => _catalog.Cards.Get(id))
                .First(d => d != null && d.IsFusionCard && d.FusionRecipeIds.Contains("FUS.ELE.01"));

            SetExactHand(ctx, new[] { "RD15_C_COM_SS01", fusionCardDef.Id }, 9301);

            var state = adapter.CaptureState();
            var legal = adapter.GetLegalCommands();
            Assert.That(legal.Any(c => c.Kind == OfficialSimCommandKind.PlayCard && c.CardInputType == CardInputType.Fusion), Is.True);

            var synergy = OfficialStrategyPolicies.CreateSynergy(_catalog);
            var chosen = synergy.SelectCommand(state, legal);

            Assert.That(chosen.Kind, Is.EqualTo(OfficialSimCommandKind.PlayCard));
            Assert.That(chosen.CardInputType, Is.EqualTo(CardInputType.Fusion), "BOT-SYNERGY ELE는 공식 융합 명령을 최우선 선택해야 한다.");
            Assert.That(chosen.PickKeys[0], Is.EqualTo("FUS.ELE.01"));

            var outcome = adapter.TryExecute(chosen, legal, out string detail);
            Assert.That(outcome, Is.Not.EqualTo(OfficialSimOutcome.IllegalCommand), detail);
            Assert.That(outcome, Is.Not.EqualTo(OfficialSimOutcome.SimulationError), detail);
            Assert.That(ctx.Allies.Any(a => !a.IsDead && a.IsFusionResult), Is.True, "공식 융합 결과 마그마 정령이 생성되어야 한다.");
        }

        [Test]
        public void V06_BotSynergy_Ele_EvaluatesAndExecutesOfficialElementImbueCommand()
        {
            var adapter = _simulator.OpenBattle(new OfficialBattleSimRequest
            {
                ClassId = "ELE",
                EncounterId = "ENC.F1.N1",
                RunSeed = 2026L,
                BattleSeed = 2026
            });
            var ctx = adapter.Context;
            ctx.Player.CurrentCrystal = 3;

            var starterElem = SpawnTestAlly(ctx, _catalog.Cards.Get("RD15_C_ELE_SM01"), SlotPosition.Front);
            SetExactHand(ctx, new[] { "RD15_C_COM_SS01", "RD15_C_COM_SS02", "RD15_C_ELE_SS01" }, 9351);

            var state = adapter.CaptureState();
            var legal = adapter.GetLegalCommands();
            Assert.That(legal.Any(c => c.CardInputType == CardInputType.AllyElement), Is.True);

            var synergy = OfficialStrategyPolicies.CreateSynergy(_catalog);
            var chosen = synergy.SelectCommand(state, legal);

            Assert.That(chosen.Kind, Is.EqualTo(OfficialSimCommandKind.PlayCard));
            Assert.That(chosen.CardInputType, Is.EqualTo(CardInputType.AllyElement), "BOT-SYNERGY ELE는 최하급 원소 정령 변환(원소 부여)을 우선해야 한다.");
            Assert.That(chosen.PickKeys[0], Is.EqualTo(starterElem.UnitId));

            var outcome = adapter.TryExecute(chosen, legal, out string detail);
            Assert.That(outcome, Is.Not.EqualTo(OfficialSimOutcome.IllegalCommand), detail);
            Assert.That(outcome, Is.Not.EqualTo(OfficialSimOutcome.SimulationError), detail);
            Assert.That(ctx.Allies.Any(a => !a.IsDead && a.DataId != "RD15_M_ELE_SM01"), Is.True, "원소 부여로 하급 원소 정령 변환이 적용되어야 한다.");
        }

        // =========================================================================
        // V07 — BOT-SYNERGY BEA 공식 진화 활성화 명령 (T02 / T01)
        // =========================================================================

        [Test]
        public void V07_BotSynergy_Bea_EvaluatesAndExecutesOfficialEvolutionSeedCommand()
        {
            var adapter = _simulator.OpenBattle(new OfficialBattleSimRequest
            {
                ClassId = "BEA",
                EncounterId = "ENC.F1.N1",
                RunSeed = 2026L,
                BattleSeed = 2026
            });
            var ctx = adapter.Context;
            ctx.Player.CurrentCrystal = 3;

            var youngWolf = SpawnTestAlly(ctx, _catalog.Cards.Get("RD15_C_BEA_SM01"), SlotPosition.Front);
            SetExactHand(ctx, new[] { "RD15_C_COM_SS01", "RD15_C_COM_SS02", "RD15_C_BEA_SS01" }, 9401);

            var state = adapter.CaptureState();
            var legal = adapter.GetLegalCommands();
            var wolfView = state.Battle.Allies.First(a => a.UnitId == youngWolf.UnitId);
            Assert.That(wolfView.Evolution, Is.Not.Null);
            Assert.That(wolfView.Evolution.NeedsSeed, Is.True);

            var synergy = OfficialStrategyPolicies.CreateSynergy(_catalog);
            var chosen = synergy.SelectCommand(state, legal);

            Assert.That(chosen.Kind, Is.EqualTo(OfficialSimCommandKind.PlayCard));
            Assert.That(chosen.CardId, Is.EqualTo("RD15_C_BEA_SS01"), "BOT-SYNERGY BEA는 성장의 씨앗으로 어린 늑대 진화를 활성화해야 한다.");
            Assert.That(chosen.PickKeys, Contains.Item(youngWolf.UnitId));

            var outcome = adapter.TryExecute(chosen, legal, out string detail);
            Assert.That(outcome, Is.Not.EqualTo(OfficialSimOutcome.IllegalCommand), detail);
            Assert.That(outcome, Is.Not.EqualTo(OfficialSimOutcome.SimulationError), detail);

            var wolfAfter = adapter.CaptureState().Battle.Allies.First(a => a.UnitId == youngWolf.UnitId);
            Assert.That(wolfAfter.Evolution.NeedsSeed, Is.False, "공식 Core 실행으로 진화 씨앗 활성화가 완료되어야 한다.");
        }

        // =========================================================================
        // V08 — BOT-SYNERGY HOL 공식 회복 및 부활 명령 (T02 / T01)
        // =========================================================================

        [Test]
        public void V08_BotSynergy_Hol_EvaluatesAndExecutesOfficialHealAndReviveCommands()
        {
            var synergy = OfficialStrategyPolicies.CreateSynergy(_catalog);

            // Part A: HOL 공식 아군 회복
            {
                var adapter = _simulator.OpenBattle(new OfficialBattleSimRequest
                {
                    ClassId = "HOL",
                    EncounterId = "ENC.F1.N1",
                    RunSeed = 2026L,
                    BattleSeed = 2026
                });
                var ctx = adapter.Context;
                ctx.Player.CurrentCrystal = 3;
                var woundedAlly = SpawnTestAlly(ctx, _catalog.Cards.Get("RD15_C_HOL_NM01"), SlotPosition.Front);
                woundedAlly.CurrentHP = 2;

                SetExactHand(ctx, new[] { "RD15_C_COM_SS01", "RD15_C_HOL_HK02" }, 9501); // 견제 + 봉합의 성언(Heal 8)

                var state = adapter.CaptureState();
                var legal = adapter.GetLegalCommands();
                var chosen = synergy.SelectCommand(state, legal);

                Assert.That(chosen.Kind, Is.EqualTo(OfficialSimCommandKind.PlayCard));
                Assert.That(chosen.CardId, Is.EqualTo("RD15_C_HOL_HK02"), "BOT-SYNERGY HOL은 부상 아군 회복을 우선해야 한다.");
                Assert.That(chosen.PickKeys, Contains.Item(woundedAlly.UnitId));

                var outcome = adapter.TryExecute(chosen, legal, out string detail);
                Assert.That(outcome, Is.Not.EqualTo(OfficialSimOutcome.IllegalCommand), detail);
                Assert.That(outcome, Is.Not.EqualTo(OfficialSimOutcome.SimulationError), detail);
                Assert.That(woundedAlly.CurrentHP, Is.GreaterThan(2));
            }

            // Part B: HOL 공식 부활 (사망 표식이 있는 버린 더미 몬스터 합법 부활 + 사망자 없을 때 미열거/미시도)
            {
                var adapter = _simulator.OpenBattle(new OfficialBattleSimRequest
                {
                    ClassId = "HOL",
                    EncounterId = "ENC.F1.N1",
                    RunSeed = 2026L,
                    BattleSeed = 2026
                });
                var ctx = adapter.Context;
                ctx.Player.CurrentCrystal = 3;
                SetExactHand(ctx, new[] { "RD15_C_COM_SS01", "RD15_C_HOL_RK01" }, 9511); // 견제 + 부활의 기도

                // B-1: 사망한 아군이 없을 때는 Revive 합법 명령이 0건이며 정책은 절대 부활을 시도하지 않는다.
                var legalNoDead = adapter.GetLegalCommands();
                Assert.That(legalNoDead.Any(c => c.CardInputType == CardInputType.Revive), Is.False);
                var chosenNoDead = synergy.SelectCommand(adapter.CaptureState(), legalNoDead);
                Assert.That(chosenNoDead.CardInputType, Is.Not.EqualTo(CardInputType.Revive));

                // B-2: 공식 전투 사망 경유로 버린 더미에 사망 표식이 있는 TOP 몬스터를 준비해 부활 명령 평가·실행 검증
                var fallenDef = _catalog.Cards.Get("RD15_C_HOL_TP01");
                var runCard = adapter.Session.Run.AddCard("RD15_C_HOL_TP01");
                var fallenCard = fallenDef.CreateCard(runCard.InstanceId);
                Assert.That(ctx.Player.Deck.AddToHand(fallenCard), Is.True);
                ctx.Player.Deck.DiscardFromHand(fallenCard);
                fallenCard.DeathMark = new CardDeathMark(DeathKind.Damage, null, 1);

                var stateWithDead = adapter.CaptureState();
                var legalWithDead = adapter.GetLegalCommands();
                Assert.That(legalWithDead.Any(c => c.CardInputType == CardInputType.Revive), Is.True);

                var chosenRevive = synergy.SelectCommand(stateWithDead, legalWithDead);
                Assert.That(chosenRevive.Kind, Is.EqualTo(OfficialSimCommandKind.PlayCard));
                Assert.That(chosenRevive.CardInputType, Is.EqualTo(CardInputType.Revive), "BOT-SYNERGY HOL은 공식 부활 명령을 최우선 선택해야 한다.");
                Assert.That(chosenRevive.PickKeys, Contains.Item(fallenCard.InstanceId.ToString()));

                var outcome = adapter.TryExecute(chosenRevive, legalWithDead, out string detail);
                Assert.That(outcome, Is.Not.EqualTo(OfficialSimOutcome.IllegalCommand), detail);
                Assert.That(outcome, Is.Not.EqualTo(OfficialSimOutcome.SimulationError), detail);
                Assert.That(ctx.Allies.Any(a => !a.IsDead && a.DataId == "RD15_C_HOL_TP01"), Is.True, "부활한 아군이 전장에 복귀해야 한다.");
            }
        }

        // =========================================================================
        // V09 — 클래스 권한 및 숨은 정보 차단 부정 시험 (T02 / T06)
        // =========================================================================

        [Test]
        public void V09_Negative_IdenticalPublicStateWithDifferentHiddenDrawPileAndRng_ProducesIdenticalChoice()
        {
            var adapterA = _simulator.OpenBattle(new OfficialBattleSimRequest
            {
                ClassId = "ELE",
                EncounterId = "ENC.F1.N1",
                RunSeed = 2026L,
                BattleSeed = 1111
            });
            var adapterB = _simulator.OpenBattle(new OfficialBattleSimRequest
            {
                ClassId = "ELE",
                EncounterId = "ENC.F1.N1",
                RunSeed = 2026L,
                BattleSeed = 9999
            });

            // 서로 다른 BattleSeed로 인해 비공개 DrawPile 카드 순서와 RNG 상태가 다름을 사전 확인
            var drawOrderA = adapterA.Context.Player.Deck.DrawPile.Select(c => c.CardId).ToArray();
            var drawOrderB = adapterB.Context.Player.Deck.DrawPile.Select(c => c.CardId).ToArray();
            Assert.That(drawOrderA, Is.Not.EqualTo(drawOrderB), "비공개 DrawPile 순서가 서로 달라야 부정 시험이 유효하다.");

            // 공개 손패·자원·전장은 100% 동일하게 고정
            var fixedHandIds = new[] { "RD15_C_ELE_SM01", "RD15_C_ELE_SS01", "RD15_C_COM_SS01", "RD15_C_COM_SS02", "RD15_C_COM_SS03" };
            SetExactHand(adapterA.Context, fixedHandIds, 7000);
            SetExactHand(adapterB.Context, fixedHandIds, 7000);
            adapterA.Context.Player.CurrentCrystal = 3;
            adapterB.Context.Player.CurrentCrystal = 3;

            long rngBeforeA = adapterA.Context.Random.ConsumedCount;
            long rngBeforeB = adapterB.Context.Random.ConsumedCount;

            var stateA = adapterA.CaptureState();
            var legalA = adapterA.GetLegalCommands();
            var stateB = adapterB.CaptureState();
            var legalB = adapterB.GetLegalCommands();

            foreach (string policyId in OfficialStrategyPolicyIds.All)
            {
                var pA = OfficialStrategyPolicies.Create(policyId, _catalog);
                var pB = OfficialStrategyPolicies.Create(policyId, _catalog);
                var cA = pA.SelectCommand(stateA, legalA);
                var cB = pB.SelectCommand(stateB, legalB);
                Assert.That(cA, Is.EqualTo(cB), $"{policyId}: 숨은 드로우 순서·RNG 차이가 공개 선택에 영향을 주면 안 된다.");
            }

            Assert.That(adapterA.Context.Random.ConsumedCount, Is.EqualTo(rngBeforeA));
            Assert.That(adapterB.Context.Random.ConsumedCount, Is.EqualTo(rngBeforeB));
        }

        [Test]
        public void V09_Negative_ClassPrivilegeIsolation_ZeroCrossClassCommandsAndZeroHiddenSlotLeak()
        {
            var hiddenSlot = new OfficialSimSlotView(
                SlotPosition.Middle, occupied: true, hidden: true, unitId: "E-HIDDEN", dataId: "RD16-B5",
                hp: 55, maxHp: 55, atk: 10, def: 1, shield: 0, intent: IntentKind.SingleAttack, intentLabel: "Hidden",
                evolution: null, fusionResult: false, element: null, intentInfo: null, bossInfo: null,
                readiness: AttackReadiness.Waiting, attacksLeft: 0, executeAuraTurns: 0, statuses: null);
            Assert.That(OfficialBattleObservation.EstimateEnemyVisibleThreat(hiddenSlot), Is.EqualTo(0));

            foreach (string cls in AllClasses)
            {
                var res = _simulator.Run(new OfficialSimRequest
                {
                    ClassId = cls,
                    Seed = 2026L,
                    Scope = OfficialSimScope.UpToFloor,
                    MaxFloor = 1
                }, OfficialStrategyPolicies.CreateSynergy(_catalog));

                Assert.That(res.IllegalCommandAttempts, Is.EqualTo(0));
                Assert.That(res.Outcome, Is.Not.EqualTo(OfficialSimOutcome.SimulationError), $"{cls}: {res.ErrorCode}");

                foreach (string trace in res.CommandTrace)
                {
                    if (cls != "NEC") Assert.That(trace, Does.Not.Contain("RD15_C_NEC_"), $"{cls}에 NEC 카드 사용 불가");
                    if (cls != "ELE") Assert.That(trace, Does.Not.Contain("RD15_C_ELE_"), $"{cls}에 ELE 카드 사용 불가");
                    if (cls != "BEA") Assert.That(trace, Does.Not.Contain("RD15_C_BEA_"), $"{cls}에 BEA 카드 사용 불가");
                    if (cls != "HOL") Assert.That(trace, Does.Not.Contain("RD15_C_HOL_"), $"{cls}에 HOL 카드 사용 불가");
                }
            }
        }

        // =========================================================================
        // V10 — 결정적 동점 처리 (T05 / T02)
        // =========================================================================

        [Test]
        public void V10_DeterministicTieBreaking_InvariantAcrossLegalCommandPermutations()
        {
            var adapter = _simulator.OpenBattle(new OfficialBattleSimRequest
            {
                ClassId = "NEC",
                EncounterId = "ENC.F1.N1",
                RunSeed = 2026L,
                BattleSeed = 2026
            });
            var ctx = adapter.Context;
            ctx.Player.CurrentCrystal = 3;
            SetExactHand(ctx, new[] { "RD15_C_NEC_SM01", "RD15_C_NEC_SM01", "RD15_C_NEC_SM01" }, 8001);

            var state = adapter.CaptureState();
            var original = adapter.GetLegalCommands().ToList();
            var reversed = original.AsEnumerable().Reverse().ToList();
            var rotated = original.Skip(2).Concat(original.Take(2)).ToList();

            foreach (string policyId in OfficialStrategyPolicyIds.All)
            {
                var p = OfficialStrategyPolicies.Create(policyId, _catalog);
                var cOrig = p.SelectCommand(state, original);
                var cRev = p.SelectCommand(state, reversed);
                var cRot = p.SelectCommand(state, rotated);

                Assert.That(cRev, Is.EqualTo(cOrig), $"{policyId} 역순 후보 목록 동점 처리 불일치");
                Assert.That(cRot, Is.EqualTo(cOrig), $"{policyId} 회전 후보 목록 동점 처리 불일치");
                Assert.That(cOrig.CardInstanceId, Is.EqualTo(8001), $"{policyId} 동점 시 Key/InstanceId 오름차순 안정 선택");
            }
        }

        // =========================================================================
        // V11 — 동일 시드 재현성 (4클래스 × 3정책 × 3시드 × 2회 = 72회 실행, T05 / T12)
        // =========================================================================

        [Test]
        public void V11_SameSeedReproducibility_4Classes_3Policies_3Seeds_2Runs_72Executions()
        {
            int combinations = 0;
            int totalExecutions = 0;
            int scopeCompleted = 0;
            int defeats = 0;

            foreach (string cls in AllClasses)
            {
                foreach (string policyId in OfficialStrategyPolicyIds.All)
                {
                    foreach (long seed in ReproSeeds)
                    {
                        var req = new OfficialSimRequest
                        {
                            ClassId = cls,
                            Seed = seed,
                            Scope = OfficialSimScope.UpToFloor,
                            MaxFloor = 1,
                            RecordCommandTrace = true,
                            RecordBoundaryStates = true
                        };

                        var runA = _simulator.Run(req, OfficialStrategyPolicies.Create(policyId, _catalog));
                        var runB = _simulator.Run(req, OfficialStrategyPolicies.Create(policyId, _catalog));
                        combinations++;
                        totalExecutions += 2;

                        if (runA.Outcome == OfficialSimOutcome.ScopeCompleted || runA.Outcome == OfficialSimOutcome.Victory) scopeCompleted++;
                        else if (runA.Outcome == OfficialSimOutcome.Defeat) defeats++;

                        string label = $"{cls}/{policyId}/seed={seed}";
                        Assert.That(runA.PolicyId, Is.EqualTo(policyId), label);
                        Assert.That(runA.IllegalCommandAttempts, Is.EqualTo(0), label + " illegal");
                        Assert.That(runA.Outcome, Is.Not.EqualTo(OfficialSimOutcome.IllegalCommand), label);
                        Assert.That(runA.Outcome, Is.Not.EqualTo(OfficialSimOutcome.SimulationError), $"{label}: {runA.ErrorCode} {runA.ErrorDetail}");
                        Assert.That(runA.Outcome, Is.Not.EqualTo(OfficialSimOutcome.Unfinished), $"{label}: {runA.EndReason}");

                        AssertRunIdentical(runA, runB, label);

                        int totalEvents = runA.Battles.Sum(b => b.EventLog.Events.Count);
                        long totalRng = runA.Battles.Sum(b => b.BattleRngConsumed);
                        TestContext.WriteLine(
                            $"V11_ROW|{cls}|{policyId}|{seed}|2|{runA.CommandsExecuted}|{totalEvents}|{runA.BoundaryStates.Count}|{totalRng}|{runA.Outcome}|{runA.IllegalCommandAttempts}|0");
                    }
                }
            }

            TestContext.WriteLine($"V11_REPRO_SUMMARY combinations={combinations} executions={totalExecutions} scopeCompleted={scopeCompleted} defeats={defeats}");
            Assert.That(combinations, Is.EqualTo(36));
            Assert.That(totalExecutions, Is.EqualTo(72));
        }

        // =========================================================================
        // V12 — 정책별 독립 비교 (동일 상태에서 3종 정책 판단 분기 검증, T12 / T02)
        // =========================================================================

        [Test]
        public void V12_IndependentPolicyComparison_ThreePoliciesDivergeByStrategicObjective()
        {
            var tempo = OfficialStrategyPolicies.CreateTempo(_catalog);
            var survive = OfficialStrategyPolicies.CreateSurvive(_catalog);
            var synergy = OfficialStrategyPolicies.CreateSynergy(_catalog);

            // 사례 1 (전투): BEA 어린 늑대 + 견제(즉시 처치 공격) + 엄폐(방어) + 성장의 씨앗(진화 시너지)
            {
                var adapter = _simulator.OpenBattle(new OfficialBattleSimRequest
                {
                    ClassId = "BEA",
                    EncounterId = "ENC.F1.N1",
                    RunSeed = 2026L,
                    BattleSeed = 2026
                });
                var ctx = adapter.Context;
                ctx.Player.CurrentCrystal = 1;
                var youngWolf = SpawnTestAlly(ctx, _catalog.Cards.Get("RD15_C_BEA_SM01"), SlotPosition.Front);
                youngWolf.CurrentHP = 3;
                // 적은 즉사 불가 체력(HP 10)으로 위협 상태 유지 → TEMPO는 선제 피해, SURVIVE는 부상 아군 Shield 보호, SYNERGY는 진화 씨앗 활성화
                var enemy = ctx.Enemies.First(e => !e.IsDead);
                enemy.CurrentHP = 10;

                SetExactHand(ctx, new[] { "RD15_C_COM_SS01", "RD15_C_COM_SS02", "RD15_C_BEA_SS01" }, 9601);

                var state = adapter.CaptureState();
                var legal = adapter.GetLegalCommands();

                var cTempo = tempo.SelectCommand(state, legal);
                var cSurvive = survive.SelectCommand(state, legal);
                var cSynergy = synergy.SelectCommand(state, legal);

                Assert.That(cTempo.CardId, Is.EqualTo("RD15_C_COM_SS01"), "BOT-TEMPO -> 공격 템포(즉시 처치)");
                Assert.That(cSurvive.CardId, Is.EqualTo("RD15_C_COM_SS02"), "BOT-SURVIVE -> 생존 방어(엄폐 Shield)");
                Assert.That(cSynergy.CardId, Is.EqualTo("RD15_C_BEA_SS01"), "BOT-SYNERGY -> 클래스 시너지(성장의 씨앗)");
                Assert.That(new[] { cTempo.Key, cSurvive.Key, cSynergy.Key }.Distinct().Count(), Is.EqualTo(3));
            }

            // 사례 2 (휴식 노드): HP 80/80(만피, 디버프 없음) 공통 버프 3후보에서 3종 정책이 각자 고유 버프 선택
            {
                var (_, legal, state) = CreateRestNodeFixture("ELE", 2026L, hp: 80, withFloorDebuff: false);
                var cTempo = tempo.SelectCommand(state, legal);
                var cSurvive = survive.SelectCommand(state, legal);
                var cSynergy = synergy.SelectCommand(state, legal);

                Assert.That(cTempo.TargetId, Is.EqualTo(NodeBuffIds.AllyAtk), "BOT-TEMPO -> NB.ALLY_ATK");
                Assert.That(cSurvive.TargetId, Is.EqualTo(NodeBuffIds.PlayerShield), "BOT-SURVIVE -> NB.PLAYER_SHIELD");
                Assert.That(cSynergy.TargetId, Is.EqualTo(NodeBuffIds.FirstCrystal), "BOT-SYNERGY -> NB.FIRST_CRYSTAL");
            }
        }

        // =========================================================================
        // V13 — 오류 및 종료 분리 (T02 / T12)
        // =========================================================================

        [Test]
        public void V13_OutcomeSeparation_SafetyCapReportsUnfinishedNotDefeatOrError()
        {
            foreach (string policyId in OfficialStrategyPolicyIds.All)
            {
                var res = _simulator.RunBattle(new OfficialBattleSimRequest
                {
                    ClassId = "NEC",
                    EncounterId = "ENC.F1.B1",
                    RunSeed = 2026L,
                    BattleSeed = 2026,
                    MaxBattleTurnsSafetyLimit = 1
                }, OfficialStrategyPolicies.Create(policyId, _catalog));

                if (res.Outcome != OfficialSimOutcome.Victory)
                {
                    Assert.That(res.Outcome, Is.EqualTo(OfficialSimOutcome.Unfinished), policyId);
                    Assert.That(res.Classification, Is.EqualTo("Unfinished"), policyId);
                    Assert.That(res.EndReason, Is.EqualTo("TurnSafetyCap:1"), policyId);
                }
            }
        }

        // =========================================================================
        // V14 — 선행 IMP-060 계약 회귀 및 정책 레지스트리 구분 (T02 / T05)
        // =========================================================================

        [Test]
        public void V14_Imp060FoundationAndPolicyRegistry_PreservedAndSeparated()
        {
            Assert.That(OfficialStrategyPolicies.IsOfficialStrategyPolicyId("BOT-TEMPO"), Is.True);
            Assert.That(OfficialStrategyPolicies.IsOfficialStrategyPolicyId("BOT-SURVIVE"), Is.True);
            Assert.That(OfficialStrategyPolicies.IsOfficialStrategyPolicyId("BOT-SYNERGY"), Is.True);
            Assert.That(OfficialStrategyPolicies.IsOfficialStrategyPolicyId("test-minimal-deterministic"), Is.False);
            Assert.That(OfficialStrategyPolicies.Create("test-minimal-deterministic", _catalog), Is.InstanceOf<MinimalOfficialTestPolicy>());
            Assert.Throws<ArgumentException>(() => OfficialStrategyPolicies.Create("UNKNOWN-POLICY", _catalog));
        }

        // =========================================================================
        // V15 — 공식 데이터 및 보호 계약 불변 (T01)
        // =========================================================================

        [Test]
        public void V15_OfficialContentFingerprintAndCatalogInvariantsUnchanged()
        {
            Assert.That(_catalog.ContentFingerprint, Is.EqualTo(ExpectedOfficialFingerprint));
            Assert.That(_catalog.OfficialCardIds.Count, Is.EqualTo(192));
            Assert.That(_catalog.Relics.All.Count, Is.EqualTo(16));
            Assert.That(OfficialPublicCatalogKnowledge.For(_catalog).ContentFingerprint, Is.EqualTo(ExpectedOfficialFingerprint));
        }

        // =========================================================================
        // PM-F01 부정·정상 시험 (F01-N01~N04, F01-P01) — 실제 V11 비교기 직접 호출
        // =========================================================================

        [Test]
        public void F01_N01_SameEventCountDifferentKind_DetectedAsMismatch()
        {
            var e0 = MakeEventEntry(0, BattleEventKind.DamageApplied, deltaValue: 3, afterValue: 5, detailCode: "D1");
            var e1 = MakeEventEntry(1, BattleEventKind.StatusChanged, deltaValue: 4, afterValue: 4, detailCode: "Shield#1");
            var e1DiffKind = MakeEventEntry(1, BattleEventKind.Healed, deltaValue: 4, afterValue: 4, detailCode: "Shield#1");

            var logA = new OfficialBattleEventLog(new[] { e0, e1 }, batchCount: 1);
            var logB = new OfficialBattleEventLog(new[] { e0, e1DiffKind }, batchCount: 1);

            // 기존 개수 비교는 동일(2 == 2)하지만, 수정된 CompareEventLogs는 종류 불일치를 검출한다.
            Assert.That(logA.Events.Count, Is.EqualTo(logB.Events.Count));
            var cmp = OfficialStateComparer.CompareEventLogs(logA, logB);
            Assert.That(cmp.IsComparable, Is.True);
            Assert.That(cmp.IsEquivalent, Is.False);
            Assert.That(cmp.Differences.Any(d => d.Contains("Event[1].Kind")), Is.True, string.Join("; ", cmp.Differences));
        }

        [Test]
        public void F01_N02_SameEventKindDifferentMeaningfulArgs_DetectedAsMismatch()
        {
            var baseEvent = MakeEventEntry(0, BattleEventKind.DamageApplied, targetSeq: 2, deltaValue: 3, afterValue: 5, detailCode: "Direct", resolutionReason: null);
            var diffDelta = MakeEventEntry(0, BattleEventKind.DamageApplied, targetSeq: 2, deltaValue: 4, afterValue: 4, detailCode: "Direct", resolutionReason: null);
            var diffTarget = MakeEventEntry(0, BattleEventKind.DamageApplied, targetSeq: 3, deltaValue: 3, afterValue: 5, detailCode: "Direct", resolutionReason: null);
            var diffDetail = MakeEventEntry(0, BattleEventKind.DamageApplied, targetSeq: 2, deltaValue: 3, afterValue: 5, detailCode: "Skill", resolutionReason: null);

            var cmpDelta = OfficialStateComparer.CompareEventLogs(new OfficialBattleEventLog(new[] { baseEvent }, 1), new OfficialBattleEventLog(new[] { diffDelta }, 1));
            Assert.That(cmpDelta.IsComparable, Is.True);
            Assert.That(cmpDelta.IsEquivalent, Is.False);
            Assert.That(cmpDelta.Differences.Any(d => d.Contains("DeltaValue")), Is.True);

            var cmpTarget = OfficialStateComparer.CompareEventLogs(new OfficialBattleEventLog(new[] { baseEvent }, 1), new OfficialBattleEventLog(new[] { diffTarget }, 1));
            Assert.That(cmpTarget.IsEquivalent, Is.False);
            Assert.That(cmpTarget.Differences.Any(d => d.Contains("TargetEntitySequence")), Is.True);

            var cmpDetail = OfficialStateComparer.CompareEventLogs(new OfficialBattleEventLog(new[] { baseEvent }, 1), new OfficialBattleEventLog(new[] { diffDetail }, 1));
            Assert.That(cmpDetail.IsEquivalent, Is.False);
            Assert.That(cmpDetail.Differences.Any(d => d.Contains("DetailCode")), Is.True);
        }

        [Test]
        public void F01_N03_SameEventContentsDifferentOrder_DetectedAsMismatch()
        {
            var first = MakeEventEntry(0, BattleEventKind.CardUsed, seq: 1, cardInstanceId: 101, detailCode: "C1");
            var second = MakeEventEntry(1, BattleEventKind.DamageApplied, seq: 2, deltaValue: 3, afterValue: 5, detailCode: "D1");
            // 내용·개수는 같으나 발생 순서만 뒤바꾼 로그
            var swapped0 = MakeEventEntry(0, BattleEventKind.DamageApplied, seq: 1, deltaValue: 3, afterValue: 5, detailCode: "D1");
            var swapped1 = MakeEventEntry(1, BattleEventKind.CardUsed, seq: 2, cardInstanceId: 101, detailCode: "C1");

            var logA = new OfficialBattleEventLog(new[] { first, second }, batchCount: 1);
            var logB = new OfficialBattleEventLog(new[] { swapped0, swapped1 }, batchCount: 1);

            Assert.That(logA.Events.Count, Is.EqualTo(logB.Events.Count));
            var cmp = OfficialStateComparer.CompareEventLogs(logA, logB);
            Assert.That(cmp.IsComparable, Is.True);
            Assert.That(cmp.IsEquivalent, Is.False);
            Assert.That(cmp.Differences.Any(d => d.Contains("Event[0].Kind")), Is.True);
        }

        [Test]
        public void F01_N04_MissingOrUncomparableEventLog_CannotPassAsEquivalent()
        {
            var validLog = new OfficialBattleEventLog(new[] { MakeEventEntry(0, BattleEventKind.JuStarted) }, 1);
            var uncompA = new OfficialBattleEventLog(Array.Empty<OfficialBattleEventEntry>(), 0, isComparable: false, uncomparableReason: "EVENT_SINK_NULL");
            var uncompB = new OfficialBattleEventLog(Array.Empty<OfficialBattleEventEntry>(), 0, isComparable: false, uncomparableReason: "EVENT_SINK_NULL");
            var unknownEnumLog = new OfficialBattleEventLog(new[] { MakeEventEntry(0, (BattleEventKind)9999) }, 1);

            var cmpNull = OfficialStateComparer.CompareEventLogs(validLog, null);
            Assert.That(cmpNull.IsComparable, Is.False);
            Assert.That(cmpNull.IsEquivalent, Is.False);

            // 두 쪽 모두 비교 불가여도 절대 PASS(IsEquivalent=true) 처리하지 않는다.
            var cmpBothUncomp = OfficialStateComparer.CompareEventLogs(uncompA, uncompB);
            Assert.That(cmpBothUncomp.IsComparable, Is.False);
            Assert.That(cmpBothUncomp.IsEquivalent, Is.False);

            // 알 수 없는 이벤트 종류는 조용히 생략하지 않고 비교 불가로 차단한다.
            var cmpUnknown = OfficialStateComparer.CompareEventLogs(unknownEnumLog, unknownEnumLog);
            Assert.That(cmpUnknown.IsComparable, Is.False);
            Assert.That(cmpUnknown.IsEquivalent, Is.False);
        }

        [Test]
        public void F01_P01_IdenticalRealBattleEventLogs_MatchedAsEquivalent()
        {
            var req = new OfficialBattleSimRequest { ClassId = "NEC", EncounterId = "ENC.F1.N1", RunSeed = 2026L, BattleSeed = 2026 };
            var resA = _simulator.RunBattle(req, OfficialStrategyPolicies.CreateTempo(_catalog));
            var resB = _simulator.RunBattle(req, OfficialStrategyPolicies.CreateTempo(_catalog));

            Assert.That(resA.Battles.Count, Is.EqualTo(1));
            Assert.That(resA.Battles[0].EventLog, Is.Not.Null);
            Assert.That(resA.Battles[0].EventLog.Events.Count, Is.GreaterThan(0));

            var cmp = OfficialStateComparer.CompareEventLogs(resA.Battles[0].EventLog, resB.Battles[0].EventLog);
            Assert.That(cmp.IsComparable, Is.True);
            Assert.That(cmp.IsEquivalent, Is.True, string.Join("; ", cmp.Differences));
            Assert.That(cmp.EventCountA, Is.EqualTo(resA.Battles[0].EventCount));
        }

        // =========================================================================
        // PM-F02 부정·정상 시험 (F02-N01~N05, F02-P01~P02) — 실제 V11 비교기 직접 호출
        // =========================================================================

        [Test]
        public void F02_N01_SameFinalStateDifferentIntermediateState_DetectedAsMismatch()
        {
            var req = new OfficialBattleSimRequest
            {
                ClassId = "NEC",
                EncounterId = "ENC.F1.N1",
                RunSeed = 2026L,
                BattleSeed = 2026,
                RecordBoundaryStates = true
            };
            var resA = _simulator.RunBattle(req, OfficialStrategyPolicies.CreateTempo(_catalog));
            var resB = _simulator.RunBattle(req, OfficialStrategyPolicies.CreateTempo(_catalog));

            // 최종 전투 상태는 100% 동일하지만, 중간 경계 스냅샷 1개만 다른 시점의 스냅샷으로 치환
            Assert.That(OfficialStateComparer.CompareBattle(resA.FinalBattleSnapshot, resB.FinalBattleSnapshot).IsEquivalent, Is.True);
            int midIdx = resB.BoundaryStates.FindIndex(r => r.BoundaryKind == OfficialBoundaryKind.AfterBattleCommand);
            Assert.That(midIdx, Is.GreaterThan(0));

            var mutated = resB.BoundaryStates.ToList();
            var orig = mutated[midIdx];
            mutated[midIdx] = new OfficialBoundaryStateRecord(
                orig.Sequence, orig.CommandIndex, orig.Command, orig.Phase, orig.NodeId, orig.EncounterId, orig.BattleIndex, orig.BoundaryKind,
                battleSnapshot: resB.BoundaryStates[0].BattleSnapshot); // 초기 상태 스냅샷으로 대체 -> 최종 상태는 동일, 중간 상태만 상이

            var cmp = OfficialStateComparer.CompareBoundaryStates(resA.BoundaryStates, mutated, resA.CommandsExecuted, resB.CommandsExecuted);
            Assert.That(cmp.IsComparable, Is.True);
            Assert.That(cmp.IsEquivalent, Is.False);
            Assert.That(cmp.Differences.Any(d => d.Contains($"Boundary[{midIdx}]") && d.Contains("BattleStateDiff")), Is.True, string.Join("; ", cmp.Differences));
        }

        [Test]
        public void F02_N02_SameCommandDifferentBoundaryState_DetectedAsMismatch()
        {
            var req = new OfficialBattleSimRequest
            {
                ClassId = "HOL",
                EncounterId = "ENC.F1.N1",
                RunSeed = 2026L,
                BattleSeed = 2026,
                RecordBoundaryStates = true
            };
            var resA = _simulator.RunBattle(req, OfficialStrategyPolicies.CreateSurvive(_catalog));
            var resB = _simulator.RunBattle(req, OfficialStrategyPolicies.CreateSurvive(_catalog));

            int targetIdx = resB.BoundaryStates.FindIndex(r => r.BoundaryKind == OfficialBoundaryKind.BeforeBattleCommand && r.CommandIndex >= 2);
            Assert.That(targetIdx, Is.GreaterThan(0));

            var mutated = resB.BoundaryStates.ToList();
            var orig = mutated[targetIdx];
            // 명령은 100% 동일하지만 해당 경계의 전투 스냅샷만 다른 시점의 스냅샷으로 치환
            mutated[targetIdx] = new OfficialBoundaryStateRecord(
                orig.Sequence, orig.CommandIndex, orig.Command, orig.Phase, orig.NodeId, orig.EncounterId, orig.BattleIndex, orig.BoundaryKind,
                battleSnapshot: resB.FinalBattleSnapshot);

            var cmp = OfficialStateComparer.CompareBoundaryStates(resA.BoundaryStates, mutated, resA.CommandsExecuted, resB.CommandsExecuted);
            Assert.That(cmp.IsComparable, Is.True);
            Assert.That(cmp.IsEquivalent, Is.False);
            Assert.That(cmp.Differences.Any(d => d.Contains($"cmd#{orig.CommandIndex}")), Is.True, string.Join("; ", cmp.Differences));
        }

        [Test]
        public void F02_N03_MissingIntermediateBoundaryRecord_DetectedAsMismatch()
        {
            var req = new OfficialBattleSimRequest
            {
                ClassId = "BEA",
                EncounterId = "ENC.F1.N1",
                RunSeed = 2026L,
                BattleSeed = 2026,
                RecordBoundaryStates = true
            };
            var resA = _simulator.RunBattle(req, OfficialStrategyPolicies.CreateSynergy(_catalog));
            var resB = _simulator.RunBattle(req, OfficialStrategyPolicies.CreateSynergy(_catalog));

            int dropIdx = resB.BoundaryStates.FindIndex(r => r.BoundaryKind == OfficialBoundaryKind.AfterBattleCommand);
            Assert.That(dropIdx, Is.GreaterThan(0));
            var truncated = resB.BoundaryStates.Where((_, idx) => idx != dropIdx).ToList();

            var cmp = OfficialStateComparer.CompareBoundaryStates(resA.BoundaryStates, truncated, resA.CommandsExecuted, resB.CommandsExecuted);
            Assert.That(cmp.IsEquivalent, Is.False);
            Assert.That(cmp.Differences.Any(d => d.Contains("MissingAfterBoundary") || d.Contains("BoundaryCount")), Is.True, string.Join("; ", cmp.Differences));

            // 빈 기록 또는 null 기록도 비교 불가/불일치로 차단한다.
            var cmpEmpty = OfficialStateComparer.CompareBoundaryStates(resA.BoundaryStates, Array.Empty<OfficialBoundaryStateRecord>(), resA.CommandsExecuted, resB.CommandsExecuted);
            Assert.That(cmpEmpty.IsComparable, Is.False);
            Assert.That(cmpEmpty.IsEquivalent, Is.False);
        }

        [Test]
        public void F02_N04_ReorderedBoundaryOrCommandCorrespondenceMismatch_DetectedAsMismatch()
        {
            var req = new OfficialBattleSimRequest
            {
                ClassId = "ELE",
                EncounterId = "ENC.F1.N1",
                RunSeed = 2026L,
                BattleSeed = 2026,
                RecordBoundaryStates = true
            };
            var resA = _simulator.RunBattle(req, OfficialStrategyPolicies.CreateTempo(_catalog));
            var resB = _simulator.RunBattle(req, OfficialStrategyPolicies.CreateTempo(_catalog));

            // (1) 관측 경계 순서 변경 검출
            var swapped = resB.BoundaryStates.ToList();
            var tmp = swapped[1];
            swapped[1] = swapped[2];
            swapped[2] = tmp;
            var cmpSwap = OfficialStateComparer.CompareBoundaryStates(resA.BoundaryStates, swapped, resA.CommandsExecuted, resB.CommandsExecuted);
            Assert.That(cmpSwap.IsEquivalent, Is.False);
            Assert.That(cmpSwap.Differences.Any(d => d.Contains("Sequence") || d.Contains("BoundaryKind")), Is.True);

            // (2) 동일 Key지만 명령 인자(CardInstanceId/Generation)가 다른 명령 대응 불일치 검출
            int cmdIdx = resB.BoundaryStates.FindIndex(r => r.Command != null);
            var orig = resB.BoundaryStates[cmdIdx];
            var forgedCmd = new OfficialSimCommand(
                orig.Command.Kind,
                orig.Command.Key,
                cardInstanceId: orig.Command.CardInstanceId + 999,
                cardId: orig.Command.CardId,
                cardInputType: orig.Command.CardInputType,
                pickKeys: orig.Command.PickKeys,
                attackerUnitId: orig.Command.AttackerUnitId,
                targetUnitId: orig.Command.TargetUnitId,
                choiceIndex: orig.Command.ChoiceIndex,
                targetId: orig.Command.TargetId,
                removeCardInstanceId: orig.Command.RemoveCardInstanceId,
                generation: orig.Command.Generation + 1);
            var badCmdList = resB.BoundaryStates.ToList();
            badCmdList[cmdIdx] = new OfficialBoundaryStateRecord(
                orig.Sequence, orig.CommandIndex, forgedCmd, orig.Phase, orig.NodeId, orig.EncounterId, orig.BattleIndex, orig.BoundaryKind,
                orig.RunSnapshot, orig.BattleSnapshot);
            var cmpCmd = OfficialStateComparer.CompareBoundaryStates(resA.BoundaryStates, badCmdList, resA.CommandsExecuted, resB.CommandsExecuted);
            Assert.That(cmpCmd.IsEquivalent, Is.False);
            Assert.That(cmpCmd.Differences.Any(d => d.Contains("Command")), Is.True, string.Join("; ", cmpCmd.Differences));
        }

        [Test]
        public void F02_N05_UncomparableBoundaryState_CannotPassEvenWhenBothSidesUncomparable()
        {
            var uncompSnap = OfficialBattleStateSnapshot.CreateUncomparableFailure("UNSTABLE_BOUNDARY_PENDING_QUEUE_ACTIONS", "Main=1");
            var rec = new OfficialBoundaryStateRecord(
                0, 0, null, OfficialSimPhase.Battle, "F1-N1", "ENC.F1.N1", 0,
                OfficialBoundaryKind.BattleInitial, battleSnapshot: uncompSnap);

            Assert.That(rec.IsComparable, Is.False);
            var cmp = OfficialStateComparer.CompareBoundaryStates(new[] { rec }, new[] { rec });
            Assert.That(cmp.IsComparable, Is.False);
            Assert.That(cmp.IsEquivalent, Is.False);
            Assert.That(cmp.UncomparableCountA, Is.EqualTo(1));
            Assert.That(cmp.UncomparableCountB, Is.EqualTo(1));
        }

        [Test]
        public void F02_P01_IdenticalRealRunBoundaryStatesAndObservationInvariance()
        {
            // 관측 기능 활성화 여부(RecordBoundaryStates=false vs true)가 게임 실행 결과·명령·이벤트·RNG를 일절 변경하지 않음을 확인 (§8)
            var reqOff = new OfficialSimRequest
            {
                ClassId = "NEC",
                Seed = 2026L,
                Scope = OfficialSimScope.UpToFloor,
                MaxFloor = 1,
                RecordCommandTrace = true,
                RecordBoundaryStates = false
            };
            var reqOn = new OfficialSimRequest
            {
                ClassId = "NEC",
                Seed = 2026L,
                Scope = OfficialSimScope.UpToFloor,
                MaxFloor = 1,
                RecordCommandTrace = true,
                RecordBoundaryStates = true
            };

            var runOff = _simulator.Run(reqOff, OfficialStrategyPolicies.CreateTempo(_catalog));
            var runOnA = _simulator.Run(reqOn, OfficialStrategyPolicies.CreateTempo(_catalog));
            var runOnB = _simulator.Run(reqOn, OfficialStrategyPolicies.CreateTempo(_catalog));

            Assert.That(runOff.BoundaryStatesRecorded, Is.False);
            Assert.That(runOff.BoundaryStates.Count, Is.EqualTo(0));
            Assert.That(runOnA.BoundaryStatesRecorded, Is.True);
            Assert.That(runOnA.BoundaryStates.Count, Is.GreaterThan(runOnA.CommandsExecuted * 2));

            // 관측 비활성 vs 활성 실행 결과 완전 일치 확인
            Assert.That(runOnA.Outcome, Is.EqualTo(runOff.Outcome));
            Assert.That(runOnA.CommandTrace, Is.EqualTo(runOff.CommandTrace));
            Assert.That(runOnA.ExecutedCommands, Is.EqualTo(runOff.ExecutedCommands));
            Assert.That(OfficialStateComparer.CompareRun(runOff.FinalRunSnapshot, runOnA.FinalRunSnapshot).IsEquivalent, Is.True);
            for (int i = 0; i < runOff.Battles.Count; i++)
            {
                Assert.That(runOnA.Battles[i].BattleRngConsumed, Is.EqualTo(runOff.Battles[i].BattleRngConsumed));
                Assert.That(OfficialStateComparer.CompareEventLogs(runOff.Battles[i].EventLog, runOnA.Battles[i].EventLog).IsEquivalent, Is.True);
            }

            // 활성 두 실행 간 경계 상태 완전 일치
            var bCmp = OfficialStateComparer.CompareBoundaryStates(runOnA.BoundaryStates, runOnB.BoundaryStates, runOnA.CommandsExecuted, runOnB.CommandsExecuted);
            Assert.That(bCmp.IsComparable, Is.True);
            Assert.That(bCmp.IsEquivalent, Is.True, string.Join("; ", bCmp.Differences));
        }

        [Test]
        public void F02_P02_SubsequentExecutionDoesNotMutatePriorBoundarySnapshots()
        {
            var adapter = _simulator.OpenBattle(new OfficialBattleSimRequest
            {
                ClassId = "NEC",
                EncounterId = "ENC.F1.N1",
                RunSeed = 2026L,
                BattleSeed = 2026
            });
            var snapBefore = adapter.CaptureBattleStateSnapshot();
            string canonicalBefore = snapBefore.CanonicalText;
            string hashBefore = snapBefore.SummaryHash;

            // 후속 명령을 실행해 Core 전투 상태를 실제로 변경
            var policy = OfficialStrategyPolicies.CreateTempo(_catalog);
            for (int step = 0; step < 3 && adapter.Context.Outcome == BattleOutcome.None; step++)
            {
                var legal = adapter.GetLegalCommands();
                var chosen = policy.SelectCommand(adapter.CaptureState(), legal);
                adapter.TryExecute(chosen, legal, out _);
            }

            var snapAfter = adapter.CaptureBattleStateSnapshot();
            Assert.That(OfficialStateComparer.CompareBattle(snapBefore, snapAfter).IsEquivalent, Is.False, "후속 실행으로 실제 전투 상태가 변해야 검증이 유효하다.");
            // 과거 캡처한 스냅샷은 후속 실행에 의해 단 1바이트도 변경되지 않아야 한다.
            Assert.That(snapBefore.CanonicalText, Is.EqualTo(canonicalBefore));
            Assert.That(snapBefore.SummaryHash, Is.EqualTo(hashBefore));
        }

        private static OfficialBattleEventEntry MakeEventEntry(
            int eventIndex,
            BattleEventKind kind,
            int seq = 1,
            int? targetSeq = null,
            int? cardInstanceId = null,
            int? deltaValue = null,
            int? afterValue = null,
            string detailCode = "",
            string resolutionReason = null) =>
            new OfficialBattleEventEntry(
                eventIndex: eventIndex,
                runId: "SIM-TEST-RUN",
                sessionSequence: 1,
                juSequence: 1,
                sequence: seq,
                causeSequence: null,
                rootSequence: 1,
                stage: BattleEventStage.Primary,
                kind: kind,
                source: BattleEventSource.Skill,
                actorEntitySequence: 1,
                targetEntitySequence: targetSeq,
                cardInstanceId: cardInstanceId,
                deltaValue: deltaValue,
                afterValue: afterValue,
                detailCode: detailCode,
                intentId: null,
                resolutionReason: resolutionReason,
                remainingReserve: null);

        // =========================================================================
        // 격리 단위 시험용 내부 헬퍼 (공식 Core API만 사용)
        // =========================================================================

        private (OfficialRunCheckpointSession Checkpoint, IReadOnlyList<OfficialSimCommand> Legal, OfficialSimState State) CreateRestNodeFixture(
            string classId, long seed, int hp, bool withFloorDebuff, bool addCurseToDeck = false)
        {
            var memFs = new SimMemoryFileSystem();
            var store = new OfficialRunCheckpointStore("mem://rest-test", memFs);
            var eventData = new GameDataLoadResult();
            var meta = MetaSaveDTO.New();
            if (!string.IsNullOrEmpty(classId) && classId != "NEC" && !meta.UnlockedClasses.Contains(classId))
                meta.UnlockedClasses.Add(classId);
            var profile = RunStartProfile.FromMeta(meta);

            var start = OfficialRunCheckpointSession.TryStartNew(
                store, _catalog, "SIM-REST-" + classId + "-" + seed, seed, classId, profile, out var cp, eventData);
            Assert.That(start, Is.EqualTo(OfficialCheckpointStatus.Ok));

            var run = cp.Run;
            // F1-N8 (공식 보스 직전 고정 휴식 노드: StageIndex = 7 -> Node = 8)
            run.Floor = 1;
            run.StageIndex = 7;
            run.CurrentHp = hp;
            if (addCurseToDeck)
                run.AddCard("CUR_002");
            if (withFloorDebuff)
            {
                bool granted = RunPersistentEffects.TryAcquireFloorDebuffFromEvent(
                    run, OfficialCrusadePressureId, "test:floor_debuff", out _, out _);
                Assert.That(granted, Is.True);
            }

            var enter = cp.TryEnterRest(out _);
            Assert.That(enter, Is.EqualTo(OfficialCheckpointStatus.Ok), cp.LastActionStatus);

            var legal = OfficialCommandEnumerator.EnumerateRun(
                cp, _catalog, eventData, null, 0,
                out var phase, out var reward, out var shop, out var rest, out var ev);
            Assert.That(phase, Is.EqualTo(OfficialSimPhase.Rest));

            var state = new OfficialSimState(
                phase, run.StartClass, run.RngSeed, _catalog.ContentFingerprint,
                run.Floor, run.Node, run.CurrentNodeId, NodeKind.Rest,
                run.CurrentHp, run.MaxHp, run.Gold, run.Outcome,
                run.Deck.Select(c => new OfficialSimCardView(c.InstanceId, c.CardId)).ToArray(),
                run.Relics.ToArray(),
                run.VisitedNodeIds.ToArray(),
                OfficialCoreSimulator.OfficialClearedFloors(run),
                rest: rest);

            return (cp, legal, state);
        }

        private static RuntimeMonster SpawnTestAlly(BattleContext ctx, CardDefinition cardDef, SlotPosition slot, RuntimeCard sourceCard = null)
        {
            Assert.That(cardDef, Is.Not.Null);
            var card = sourceCard ?? cardDef.CreateCard(9800 + (int)slot);
            var monster = MonsterFactory.FromCard(ctx, cardDef, card);
            var summon = ctx.Field.TrySummonAlly(monster, slot, ctx);
            Assert.That(summon, Is.EqualTo(SummonResult.Placed));
            ctx.Queue.Process();
            return monster;
        }

        private RuntimeMonster SpawnTestToken(BattleContext ctx, string tokenMonsterId, SlotPosition slot)
        {
            var row = _catalog.Raw.Schema.RowsOf(SchemaTableNames.AllyMonsterDef)
                .First(r => string.Equals(r.Str("id"), tokenMonsterId, StringComparison.Ordinal));
            var monster = new RuntimeMonster("T-" + (int)slot, tokenMonsterId, row.Int("hp"), row.Int("atk"), row.Int("def"), null, isToken: true);
            var summon = ctx.Field.TrySummonAlly(monster, slot, ctx);
            Assert.That(summon, Is.EqualTo(SummonResult.Placed));
            ctx.Queue.Process();
            return monster;
        }

        private void SetExactHand(BattleContext ctx, IReadOnlyList<string> cardIds, int baseInstanceId)
        {
            ctx.Player.Deck.DiscardHand();
            for (int i = 0; i < cardIds.Count; i++)
            {
                var card = _catalog.Cards.Get(cardIds[i]).CreateCard(baseInstanceId + i);
                Assert.That(ctx.Player.Deck.AddToHand(card), Is.True);
            }
        }

        private static void AssertRunIdentical(OfficialSimResult a, OfficialSimResult b, string label)
        {
            Assert.That(b.Outcome, Is.EqualTo(a.Outcome), label + " Outcome");
            Assert.That(b.Classification, Is.EqualTo(a.Classification), label + " Classification");
            Assert.That(b.EndReason, Is.EqualTo(a.EndReason), label + " EndReason");
            Assert.That(b.FloorReached, Is.EqualTo(a.FloorReached), label + " FloorReached");
            Assert.That(b.NodesCompleted, Is.EqualTo(a.NodesCompleted), label + " NodesCompleted");
            Assert.That(b.FinalNodeId, Is.EqualTo(a.FinalNodeId), label + " FinalNodeId");
            Assert.That(b.FinalHp, Is.EqualTo(a.FinalHp), label + " FinalHp");
            Assert.That(b.FinalGold, Is.EqualTo(a.FinalGold), label + " FinalGold");
            Assert.That(b.CommandsExecuted, Is.EqualTo(a.CommandsExecuted), label + " CommandsExecuted");
            Assert.That(b.CommandTrace, Is.EqualTo(a.CommandTrace), label + " CommandTrace");
            Assert.That(b.ExecutedCommands, Is.EqualTo(a.ExecutedCommands), label + " ExecutedCommands (full args)");
            Assert.That(b.FinalStateHash, Is.EqualTo(a.FinalStateHash), label + " FinalStateHash");
            Assert.That(b.Battles.Count, Is.EqualTo(a.Battles.Count), label + " Battles.Count");

            // PM-F02 / EXEC-03 R01~R05: 계층 A(단일 실행 독립 유효성) + 계층 B(결정적 일치) 통합 검증
            var fullCmp = OfficialStateComparer.CompareSimResults(a, b, requireBoundaryStates: true);
            Assert.That(fullCmp.ValidationA.IsValid, Is.True, label + " LayerA(a): " + string.Join("; ", fullCmp.ValidationA.Issues));
            Assert.That(fullCmp.ValidationB.IsValid, Is.True, label + " LayerA(b): " + string.Join("; ", fullCmp.ValidationB.Issues));
            Assert.That(fullCmp.IsComparable, Is.True, label + " SimComparison uncomparable: " + string.Join("; ", fullCmp.Differences));
            Assert.That(fullCmp.IsEquivalent, Is.True, label + " SimComparison diff: " + string.Join("; ", fullCmp.Differences));

            // PM-F02: 공식 명령 실행 경계별 중간 상태 및 명령 대응 완전 비교
            Assert.That(a.BoundaryStatesRecorded, Is.True, label + " BoundaryStatesRecorded(a)");
            Assert.That(b.BoundaryStatesRecorded, Is.True, label + " BoundaryStatesRecorded(b)");
            var boundaryCmp = OfficialStateComparer.CompareBoundaryStates(
                a.BoundaryStates, b.BoundaryStates,
                a.CommandsExecuted, b.CommandsExecuted,
                a.Battles.Count, b.Battles.Count,
                a.ExecutedCommands, b.ExecutedCommands,
                a.IsStandaloneBattle);
            Assert.That(boundaryCmp.IsComparable, Is.True, label + " Boundary uncomparable: " + string.Join("; ", boundaryCmp.Differences));
            Assert.That(boundaryCmp.IsEquivalent, Is.True, label + " Boundary diff: " + string.Join("; ", boundaryCmp.Differences));

            var runDiff = OfficialStateComparer.CompareRun(a.FinalRunSnapshot, b.FinalRunSnapshot);
            Assert.That(runDiff.IsComparable, Is.True, label + " RunSnapshot uncomparable");
            Assert.That(runDiff.IsEquivalent, Is.True, label + " RunSnapshot diff: " + string.Join("; ", runDiff.Differences));

            for (int i = 0; i < a.Battles.Count; i++)
            {
                Assert.That(b.Battles[i].EventCount, Is.EqualTo(a.Battles[i].EventCount), $"{label} battle[{i}] EventCount");
                // PM-F01: 실제 이벤트 내용·인자·순서 완전 비교
                var evCmp = OfficialStateComparer.CompareEventLogs(a.Battles[i].EventLog, b.Battles[i].EventLog);
                Assert.That(evCmp.IsComparable, Is.True, $"{label} battle[{i}] EventLog uncomparable: " + string.Join("; ", evCmp.Differences));
                Assert.That(evCmp.IsEquivalent, Is.True, $"{label} battle[{i}] EventLog diff: " + string.Join("; ", evCmp.Differences));
                Assert.That(a.Battles[i].EventLog.Events.Count, Is.EqualTo(a.Battles[i].EventCount), $"{label} battle[{i}] EventLog count sync");

                Assert.That(b.Battles[i].BattleRngConsumed, Is.EqualTo(a.Battles[i].BattleRngConsumed), $"{label} battle[{i}] BattleRngConsumed");
                var bDiff = OfficialStateComparer.CompareBattle(a.Battles[i].FinalBattleSnapshot, b.Battles[i].FinalBattleSnapshot);
                Assert.That(bDiff.IsComparable, Is.True, $"{label} battle[{i}] snapshot uncomparable");
                Assert.That(bDiff.IsEquivalent, Is.True, $"{label} battle[{i}] snapshot diff: " + string.Join("; ", bDiff.Differences));
            }
        }

        private sealed class LegalAuditPolicyWrapper : IOfficialSimulationPolicy
        {
            private readonly IOfficialSimulationPolicy _inner;
            public int TotalDecisions { get; private set; }
            public int NonLegalSelections { get; private set; }
            public string PolicyId => _inner.PolicyId;
            public string PolicyVersion => _inner.PolicyVersion;

            public LegalAuditPolicyWrapper(IOfficialSimulationPolicy inner)
            {
                _inner = inner;
            }

            public void BeginRun(OfficialSimRunContext context) => _inner.BeginRun(context);
            public void BeginBattle(OfficialSimBattleContext context) => _inner.BeginBattle(context);

            public OfficialSimCommand SelectCommand(OfficialSimState state, IReadOnlyList<OfficialSimCommand> legalCommands)
            {
                TotalDecisions++;
                var chosen = _inner.SelectCommand(state, legalCommands);
                if (chosen == null || !legalCommands.Any(c => c.Equals(chosen)))
                    NonLegalSelections++;
                return chosen;
            }
        }
    }
}
