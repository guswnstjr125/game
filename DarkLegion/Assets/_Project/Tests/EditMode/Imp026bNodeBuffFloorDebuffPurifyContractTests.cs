using System;
using System.Collections.Generic;
using System.Linq;
using DarkLegion.Core;
using NUnit.Framework;

namespace DarkLegion.Tests.EditMode
{
    /// <summary>
    /// IMP-026B (#170) 노드 버프·층 디버프·정화 공식 계약 테스트
    /// (`RD-10` §§2·6·7·8·9·10·12, `RD-11` P03, `RD-18` §7·§10).
    /// 역사 테스트 후보 12건(T10-11~20, T10-23, T10-29) 및 필수 시나리오 20건을 검증한다.
    /// </summary>
    [Category("IMP-026B")]
    public class Imp026bNodeBuffFloorDebuffPurifyContractTests
    {
        private GameDataLoadResult _data;

        [SetUp]
        public void SetUp()
        {
            _data = GameDataLoader.Load(StageOneBattleSim.Data());
        }

        private RunState NewRun(string id = "RUN-026B", long seed = 2026026L, string startClass = "ELE", RunMode mode = RunMode.FiveFloors)
        {
            return RunFlow.NewRun(
                id,
                seed,
                startClass,
                80,
                new[] { "NEC_MON_001", "NEC_MON_001", "NEC_SKL_001", "HOL_SKL_001" },
                new string[0],
                tutorialEnabled: false,
                mode: mode);
        }

        private BattleContext NewStandaloneBattle(RunState run, NodeKind kind, int seed = 2601)
        {
            var ctx = new BattleContext(seed)
            {
                Cards = _data.Cards,
                EnemyKits = _data.EnemyKits,
                BossPatterns = _data.BossPatterns,
                Fusion = _data.Fusion,
                BattleNodeKind = kind,
                BattleFloor = run.Floor,
                BattleNodeId = run.CurrentNodeId
            };
            ctx.AttachIdRegistry(run.EnsureIdRegistry().BeginBattleSession());
            var cards = run.Deck.OrderBy(c => c.InstanceId)
                .Select(c =>
                {
                    var rc = _data.Cards.Get(c.CardId).CreateCard(c.InstanceId, c.Upgraded);
                    rc.IsFromRunDeck = true;
                    return rc;
                }).ToList();
            var deck = new RuntimeDeck(cards, ctx.Random);
            ctx.Player = new RuntimePlayer("P", run.MaxHp, deck, run.StartClass) { CurrentHP = run.CurrentHp };
            ctx.AttachRunPersistentEffects(run);
            var enemy = new RuntimeEnemy("E1", "ENE_1F_GHO_001", 40, 4, 0, kind == NodeKind.Boss);
            if (kind == NodeKind.Boss) Assert.IsTrue(ctx.Field.PlaceBoss(enemy, ctx));
            else Assert.IsTrue(ctx.Field.PlaceEnemy(enemy, SlotPosition.Front, ctx));
            return ctx;
        }

        private static void WinBattle(BattleContext ctx)
        {
            ctx.ExecuteJudgment(
                new JudgmentInputRecord("KillAllEnemies", ctx.Player.EntityId),
                c =>
                {
                    foreach (var e in c.Enemies.Where(x => !x.IsDead).ToArray())
                        c.Queue.EnqueueMain(new DamageAction { Source = c.Player, Target = e, BaseDamage = 999, IgnoreDefense = true, IgnoreShield = true });
                },
                JudgmentInputKind.System);
            Assert.AreEqual(BattleOutcome.Victory, ctx.Outcome);
        }

        // =========================================================================
        // A. 노드 버프 (T10-11, T10-12, T10-13, T10-14, T10-15)
        // =========================================================================

        [Test]
        public void T10_11_DurationTable70_25_5_BoundariesExpectedValue_AcquireConsumesRngOnce_CancelAndInvalidConsumeZero()
        {
            Assert.AreEqual(100, NodeBuffDurationTable.Weight1Node + NodeBuffDurationTable.Weight2Nodes + NodeBuffDurationTable.Weight3Nodes);
            Assert.AreEqual(1.35, NodeBuffDurationTable.ExpectedDuration, 1e-9);

            // 결정적 경계값 검증 (0..69 -> 1, 70..94 -> 2, 95..99 -> 3)
            Assert.AreEqual(1, NodeBuffDurationTable.DurationFromRoll(0));
            Assert.AreEqual(1, NodeBuffDurationTable.DurationFromRoll(69));
            Assert.AreEqual(2, NodeBuffDurationTable.DurationFromRoll(70));
            Assert.AreEqual(2, NodeBuffDurationTable.DurationFromRoll(94));
            Assert.AreEqual(3, NodeBuffDurationTable.DurationFromRoll(95));
            Assert.AreEqual(3, NodeBuffDurationTable.DurationFromRoll(99));
            Assert.Throws<ArgumentOutOfRangeException>(() => NodeBuffDurationTable.DurationFromRoll(-1));
            Assert.Throws<ArgumentOutOfRangeException>(() => NodeBuffDurationTable.DurationFromRoll(100));

            var run = NewRun("T10-11", 1101L);
            var rng = run.EnsureRngStreams().Get(RngStreamKey.ForNodeBuff(run.Floor, run.StageIndex));
            long beforeCancel = rng.ConsumedCount;

            // 취소 시 난수 소비 0, 버프 추가 0
            Assert.AreEqual(NodeBuffAcquireResult.Cancelled, RunPersistentEffects.CancelNodeBuffAcquisition(run));
            Assert.AreEqual(beforeCancel, rng.ConsumedCount, "취소 경로는 난수를 소비하지 않는다");
            Assert.AreEqual(0, run.NodeBuffs.Count);

            // 무효 입력(빈 정의 / 수치 0 이하)은 난수 소비 0
            Assert.IsFalse(RunPersistentEffects.TryAcquireNodeBuff(run, "", rng, out _, out var badDef));
            Assert.AreEqual(NodeBuffAcquireResult.InvalidDefinition, badDef);
            Assert.AreEqual(beforeCancel, rng.ConsumedCount, "무효 정의는 난수를 소비하지 않는다");

            Assert.IsFalse(RunPersistentEffects.TryAcquireNodeBuff(run, NodeBuffIds.AllyAtk, rng, out _, out var badVal, valueOverride: 0));
            Assert.AreEqual(NodeBuffAcquireResult.InvalidValue, badVal);
            Assert.AreEqual(beforeCancel, rng.ConsumedCount, "수치 0은 난수를 소비하지 않는다");

            // 정상 거래 성립 시 기간 추첨 1회 (1~3노드)
            Assert.IsTrue(RunPersistentEffects.TryAcquireNodeBuff(run, NodeBuffIds.AllyAtk, rng, out var buff, out var ok));
            Assert.AreEqual(NodeBuffAcquireResult.Ok, ok);
            Assert.IsNotNull(buff);
            Assert.That(buff.RemainingNodes, Is.InRange(1, 3));
            Assert.Greater(rng.ConsumedCount, beforeCancel, "정상 획득 시 Core RNG를 소비한다");
            Assert.AreEqual(1, run.NodeBuffs.Count);
            Assert.IsTrue(run.IdRegistry.Validate(buff.InstanceId, RunInstanceKind.NodeBuff).IsValid);
        }

        [Test]
        public void T10_11_Determinism_SameSeedAndInputsProduceIdenticalDurationsIdsAndEvents()
        {
            string ExecuteRun()
            {
                var run = NewRun("DET-026B", 777026L);
                var rng = run.EnsureRngStreams().Get(RngStreamKey.ForNodeBuff(run.Floor, run.StageIndex));
                Assert.IsTrue(RunPersistentEffects.TryAcquireNodeBuff(run, NodeBuffIds.AllyAtk, rng, out var b1, out _));
                Assert.IsTrue(RunPersistentEffects.TryAcquireNodeBuff(run, NodeBuffIds.PlayerShield, rng, out var b2, out _));
                Assert.IsTrue(RunPersistentEffects.TryAcquireNodeBuff(run, NodeBuffIds.FirstCrystal, rng, out var b3, out _));
                RunFlow.CompleteNode(run); // F1-N1 완료 -> 획득 노드라 차감 없음
                RunFlow.CompleteNode(run); // F1-N2 완료 -> 3개 모두 -1
                return string.Join("|",
                    $"{b1.InstanceId}:{b1.RemainingNodes}",
                    $"{b2.InstanceId}:{b2.RemainingNodes}",
                    $"{b3.InstanceId}:{b3.RemainingNodes}",
                    rng.ConsumedCount,
                    string.Join(",", run.EffectEvents.Select(e => $"{e.Sequence}:{e.Kind}:{e.DefinitionId}:{e.BeforeValue}>{e.AfterValue}")));
            }

            string first = ExecuteRun();
            string second = ExecuteRun();
            Assert.AreEqual(first, second, "동일 시드·동일 입력은 기간·ID·사건 순서가 완전히 일치해야 한다");
        }

        [Test]
        public void T10_12_DuplicateDefinitionAndDifferentBuffsCoexist_IndependentDecrementAndExpiry()
        {
            var run = NewRun("T10-12", 1201L);
            // 기간 1짜리, 기간 3짜리 동일 정의 2인스턴스 + 다른 정의 1인스턴스
            var rng1 = FindRngForDuration(1);
            var rng3 = FindRngForDuration(3);
            var rng2 = FindRngForDuration(2);

            Assert.IsTrue(RunPersistentEffects.TryAcquireNodeBuff(run, NodeBuffIds.AllyAtk, rng1, out var atkShort, out _));
            Assert.IsTrue(RunPersistentEffects.TryAcquireNodeBuff(run, NodeBuffIds.AllyAtk, rng3, out var atkLong, out _));
            Assert.IsTrue(RunPersistentEffects.TryAcquireNodeBuff(run, NodeBuffIds.PlayerShield, rng2, out var shieldBuff, out _));

            Assert.AreNotEqual(atkShort.InstanceId, atkLong.InstanceId, "동일 정의도 독립 런 인스턴스 ID를 가진다");
            Assert.AreEqual((1, 3, 2), (atkShort.RemainingNodes, atkLong.RemainingNodes, shieldBuff.RemainingNodes));

            // F1-N1 완료(획득 노드): 차감 없음
            RunFlow.CompleteNode(run);
            Assert.AreEqual((1, 3, 2), (atkShort.RemainingNodes, atkLong.RemainingNodes, shieldBuff.RemainingNodes));

            // F1-N2 완료: atkShort 1->0 만료, atkLong 3->2, shieldBuff 2->1
            RunFlow.CompleteNode(run);
            Assert.AreEqual(2, run.NodeBuffs.Count, "만료된 인스턴스만 제거되고 나머지 2개는 유지");
            Assert.IsFalse(run.NodeBuffs.Contains(atkShort));
            Assert.IsFalse(run.IdRegistry.Validate(atkShort.InstanceId).IsValid, "만료된 인스턴스 ID는 폐기");
            Assert.AreEqual(2, atkLong.RemainingNodes);
            Assert.AreEqual(1, shieldBuff.RemainingNodes);
            Assert.IsTrue(run.IdRegistry.Validate(atkLong.InstanceId).IsValid);

            // F1-N3 완료: shieldBuff 1->0 만료, atkLong 2->1 유지
            RunFlow.CompleteNode(run);
            Assert.AreEqual(1, run.NodeBuffs.Count);
            Assert.AreSame(atkLong, run.NodeBuffs[0]);
            Assert.AreEqual(1, atkLong.RemainingNodes);
        }

        [Test]
        public void T10_13_NewlyAcquiredBuffNotDecrementedOnAcquisitionNode_AndActivatesFromNextNode()
        {
            var run = NewRun("T10-13", 1301L);
            Assert.IsTrue(RunPersistentEffects.TryAcquireNodeBuff(run, NodeBuffIds.AllyAtk, FindRngForDuration(2), out var existing, out _));
            Assert.IsFalse(existing.IsActiveAtNode("F1-N1"), "획득 노드(F1-N1)에서는 아직 미활성 (RD-10 B02)");

            // F1-N1 완료 -> F1-N2 진입
            RunFlow.CompleteNode(run);
            Assert.AreEqual("F1-N2", run.CurrentNodeId);
            Assert.AreEqual(2, existing.RemainingNodes, "획득 노드 완료 시 차감 없음");
            Assert.IsTrue(existing.IsActiveAtNode("F1-N2"), "다음 노드(F1-N2)부터 활성");

            // F1-N2에서 신규 버프 획득
            Assert.IsTrue(RunPersistentEffects.TryAcquireNodeBuff(run, NodeBuffIds.PlayerShield, FindRngForDuration(2), out var newlyAcquired, out _));
            Assert.IsFalse(newlyAcquired.IsActiveAtNode("F1-N2"), "F1-N2 신규 버프는 F1-N2에서 미활성");

            // F1-N2 전투 진입 시 기존 버프만 활성, 신규 버프는 미활성
            var battleN2 = NewStandaloneBattle(run, NodeKind.Battle);
            Assert.AreEqual(1, battleN2.ActiveBattleNodeBuffs.Count);
            Assert.AreEqual(existing.InstanceId, battleN2.ActiveBattleNodeBuffs[0].InstanceId);

            // F1-N2 완료: 기존만 -1 (2->1), 신규는 2 유지
            RunFlow.CompleteNode(run);
            Assert.AreEqual("F1-N3", run.CurrentNodeId);
            Assert.AreEqual(1, existing.RemainingNodes, "기존 버프만 -1 차감");
            Assert.AreEqual(2, newlyAcquired.RemainingNodes, "획득 노드에서 새로 얻은 버프는 차감 제외");
            Assert.IsTrue(newlyAcquired.IsActiveAtNode("F1-N3"), "신규 버프는 다음 노드(F1-N3)부터 활성");
        }

        [Test]
        public void T10_14_AllNodeTypesDecrementExistingBuffsOnCompletion_UnfinishedInspectionDoesNotDecrement()
        {
            var run = NewRun("T10-14", 1401L, mode: RunMode.FiveFloors);
            // F2-N1에서 시작해 Battle(N1)->Battle(N2)->Event(N3)->Battle(N4)->Elite(N5)->Shop(N6)->Battle(N7)->Rest(N8) 순회
            run.Floor = 2;
            run.StageIndex = 0; // F2-N1 (Battle)

            Assert.IsTrue(RunPersistentEffects.TryAcquireNodeBuff(run, NodeBuffIds.AllyAtk, FindRngForDuration(3), out var b1, out _));
            RunFlow.CompleteNode(run); // F2-N1 완료 -> F2-N2 (Battle), b1=3
            Assert.AreEqual(NodeKind.Battle, RunMap.KindOf(run));

            // 전투 종료만으로는 노드 버프가 줄거나 사라지지 않는다 (RD-10 B03)
            var battle = NewStandaloneBattle(run, NodeKind.Battle);
            battle.EndBattleCleanup();
            Assert.AreEqual(3, b1.RemainingNodes, "전투 종료만으로 노드 버프가 차감·제거되지 않는다");

            // 미완료 조회(휴식 옵션 조회·정화 후보 조회)는 차감 없음
            _ = RestFlow.Options(run, _data);
            _ = RunPersistentEffects.PurifiableFloorDebuffs(run);
            Assert.AreEqual(3, b1.RemainingNodes);

            // Battle(N2) 완료: 3 -> 2
            RunFlow.CompleteNode(run);
            Assert.AreEqual(NodeKind.Event, RunMap.KindOf(run));
            Assert.AreEqual(2, b1.RemainingNodes);

            // Event(N3) 완료: 2 -> 1
            RunFlow.CompleteNode(run);
            Assert.AreEqual(NodeKind.Battle, RunMap.KindOf(run));
            Assert.AreEqual(1, b1.RemainingNodes);

            // N4에서 새 버프(3노드) 획득 후 N4 완료 -> N5(Elite), N5 완료 -> N6(Shop), N6 완료 -> N7(Battle), N7 완료 -> N8(Rest)
            Assert.IsTrue(RunPersistentEffects.TryAcquireNodeBuff(run, NodeBuffIds.FirstCrystal, FindRngForDuration(3), out var b2, out _));
            RunFlow.CompleteNode(run); // Battle(N4) 완료: b1 만료, b2=3 유지
            Assert.AreEqual(NodeKind.Elite, RunMap.KindOf(run));
            Assert.AreEqual(3, b2.RemainingNodes);

            RunFlow.CompleteNode(run); // Elite(N5) 완료: b2 3->2
            Assert.AreEqual(NodeKind.Shop, RunMap.KindOf(run));
            Assert.AreEqual(2, b2.RemainingNodes);

            RunFlow.CompleteNode(run); // Shop(N6) 완료: b2 2->1
            Assert.AreEqual(NodeKind.Battle, RunMap.KindOf(run));
            Assert.AreEqual(1, b2.RemainingNodes);

            Assert.IsTrue(RunPersistentEffects.TryAcquireNodeBuff(run, NodeBuffIds.PlayerShield, FindRngForDuration(2), out var b3, out _));
            RunFlow.CompleteNode(run); // Battle(N7) 완료: b2 만료, b3=2 유지
            Assert.AreEqual(NodeKind.Rest, RunMap.KindOf(run));
            Assert.AreEqual(2, b3.RemainingNodes);

            RunFlow.CompleteNode(run); // Rest(N8) 완료: b3 2->1
            Assert.AreEqual(NodeKind.Boss, RunMap.KindOf(run));
            Assert.AreEqual(1, b3.RemainingNodes);
        }

        [Test]
        public void T10_15_DuplicateNodeCompletionKey_DecrementsOnlyOnce()
        {
            var run = NewRun("T10-15", 1501L);
            Assert.IsTrue(RunPersistentEffects.TryAcquireNodeBuff(run, NodeBuffIds.AllyAtk, FindRngForDuration(3), out var buff, out _));
            RunFlow.CompleteNode(run); // F1-N1 완료 -> F1-N2, buff=3

            // F1-N2 완료 첫 호출: 3 -> 2
            Assert.IsTrue(RunPersistentEffects.ProcessNodeCompletion(run, "F1-N2"));
            Assert.AreEqual(2, buff.RemainingNodes);

            // 동일 노드 ID로 중복 호출: 변화 0
            int eventsBefore = run.EffectEvents.Count;
            Assert.IsFalse(RunPersistentEffects.ProcessNodeCompletion(run, "F1-N2"), "동일 완료 키 재호출은 무시되어야 한다");
            Assert.AreEqual(2, buff.RemainingNodes, "이중 차감 금지");
            Assert.AreEqual(eventsBefore, run.EffectEvents.Count);
        }

        // =========================================================================
        // B. 층 디버프 (T10-16, T10-17, T10-18, T10-20, T10-29 + 비상 중단 T10-26)
        // =========================================================================

        [Test]
        public void T10_16_EliteAndEventFloorDebuff_ImmediateBattleEffect_SingleNormalSettlement_IdempotentResettlement()
        {
            var run = NewRun("T10-16", 1601L);
            run.StageIndex = 4; // F1-N5 (Elite)
            Assert.AreEqual(NodeKind.Elite, RunMap.KindOf(run));

            var battle = NewStandaloneBattle(run, NodeKind.Elite);
            battle.StartPlayerTurn();

            // 정예 전투에서 지정 효과 성공 -> 즉시 전투 효과(Vulnerable) + 세션 후보 기록, 아직 런에는 미반영
            var inflict = battle.TryInflictFloorDebuff(SchemaInvariants.CrusadePressureId, "ELITE_ACT_1", FloorDebuffEffectKind.BattleStartPlayerVulnerable, value: 1);
            Assert.AreEqual(FloorDebuffAcquireResult.Ok, inflict);
            Assert.AreEqual(1, battle.Player.Statuses.Stacks(StatusType.Vulnerable), "정예 지정 효과 성공 시 전투에 즉시 적용");
            Assert.AreEqual(1, battle.PendingFloorDebuffCandidates.Count);
            Assert.AreEqual(0, run.FloorDebuffs.Count, "정상 정산 전에는 런 확정 목록에 반영하지 않는다");

            // 정상 정산(승리): 후보 1회 런 반영
            WinBattle(battle);
            RunBattle.Finish(run, battle);
            Assert.AreEqual(1, run.FloorDebuffs.Count, "정상 정산 시 1회 런 반영");
            Assert.AreEqual(SchemaInvariants.CrusadePressureId, run.FloorDebuffs[0].DefinitionId);
            Assert.AreEqual(1, run.FloorDebuffs[0].Floor);
            Assert.AreEqual(FloorDebuffSourceKind.EliteBattle, run.FloorDebuffs[0].SourceKind);

            // 동일 정산 재호출: 중복 반영 없음
            int eventsBefore = run.EffectEvents.Count;
            Assert.AreEqual(0, RunPersistentEffects.SettleBattleFloorDebuffs(run, battle));
            Assert.AreEqual(1, run.FloorDebuffs.Count);
            Assert.AreEqual(eventsBefore, run.EffectEvents.Count);

            // 이벤트 선택 확정 시 1회 반영 + 동일 원인 ID 재호출 차단
            Assert.IsTrue(RunPersistentEffects.TryAcquireFloorDebuffFromEvent(run, "FD.TEST_EVENT_HEX", "EVT_F1_N3_OPT1", out var evtDebuff, out var evtRes, FloorDebuffEffectKind.Custom, 2));
            Assert.AreEqual(FloorDebuffAcquireResult.Ok, evtRes);
            Assert.AreEqual(2, run.FloorDebuffs.Count);
            Assert.AreEqual(FloorDebuffSourceKind.Event, evtDebuff.SourceKind);

            Assert.IsFalse(RunPersistentEffects.TryAcquireFloorDebuffFromEvent(run, "FD.TEST_EVENT_HEX_2", "EVT_F1_N3_OPT1", out _, out var dupCause, FloorDebuffEffectKind.Custom, 2));
            Assert.AreEqual(FloorDebuffAcquireResult.AlreadyPresent, dupCause, "동일 인과 ID 재처리 차단");
        }

        [Test]
        public void T10_17_NormalBattleCannotInflictNewFloorDebuff_ButAppliesAlreadyHeldFloorDebuff()
        {
            var run = NewRun("T10-17", 1701L);
            run.StageIndex = 0; // F1-N1 (Battle)

            // 1) 일반 전투에서 신규 층 디버프 부여 시도 -> 거부, 상태·후보·사건 불변
            var normalBattle = NewStandaloneBattle(run, NodeKind.Battle);
            normalBattle.StartPlayerTurn();
            var forbidden = normalBattle.TryInflictFloorDebuff(SchemaInvariants.CrusadePressureId, "NRM_BAD_1");
            Assert.AreEqual(FloorDebuffAcquireResult.ForbiddenSource, forbidden, "일반 전투의 층 디버프 신규 부여는 금지 (RD-10 D01)");
            Assert.AreEqual(0, normalBattle.PendingFloorDebuffCandidates.Count);
            Assert.AreEqual(0, normalBattle.Player.Statuses.Stacks(StatusType.Vulnerable));
            Assert.AreEqual(0, run.FloorDebuffs.Count);

            // 2) 합법 출처(이벤트)로 이미 보유한 층 디버프는 일반 전투에서 정상 적용된다
            Assert.IsTrue(RunPersistentEffects.TryAcquireFloorDebuffFromEvent(run, SchemaInvariants.CrusadePressureId, "EVT_LEGAL_1", out _, out _));
            var normalBattle2 = NewStandaloneBattle(run, NodeKind.Battle, seed: 2602);
            normalBattle2.StartPlayerTurn();
            Assert.AreEqual(1, normalBattle2.ActiveBattleFloorDebuffs.Count);
            Assert.AreEqual(1, normalBattle2.Player.Statuses.Stacks(StatusType.Vulnerable), "이미 보유한 층 디버프는 일반 전투에서도 적용");
        }

        [Test]
        public void T10_18_SameFloorSameDefinitionDuplicateBlockedAcrossConfirmedAndPending_DifferentDefinitionsCoexist()
        {
            var run = NewRun("T10-18", 1801L);
            run.StageIndex = 4; // F1-N5 (Elite)
            Assert.IsTrue(RunPersistentEffects.TryAcquireFloorDebuffFromEvent(run, SchemaInvariants.CrusadePressureId, "EVT_1", out _, out _));

            var elite = NewStandaloneBattle(run, NodeKind.Elite);
            elite.StartPlayerTurn();

            // 이미 런에 확정된 동일 정의 부여 시도 -> 거부
            Assert.AreEqual(FloorDebuffAcquireResult.AlreadyPresent,
                elite.TryInflictFloorDebuff(SchemaInvariants.CrusadePressureId, "ELITE_DUP_CONFIRMED"));
            Assert.AreEqual(0, elite.PendingFloorDebuffCandidates.Count);

            // 서로 다른 정의는 공존 허용
            Assert.AreEqual(FloorDebuffAcquireResult.Ok,
                elite.TryInflictFloorDebuff("FD.TEST_CORROSION", "ELITE_NEW_1", FloorDebuffEffectKind.Custom, 1));
            Assert.AreEqual(1, elite.PendingFloorDebuffCandidates.Count);

            // 같은 전투에서 미정산 후보와 동일한 정의 반복 부여 시도 -> 거부
            Assert.AreEqual(FloorDebuffAcquireResult.AlreadyPresent,
                elite.TryInflictFloorDebuff("FD.TEST_CORROSION", "ELITE_NEW_2", FloorDebuffEffectKind.Custom, 1));
            Assert.AreEqual(1, elite.PendingFloorDebuffCandidates.Count);

            // 또 다른 정의는 공존 허용
            Assert.AreEqual(FloorDebuffAcquireResult.Ok,
                elite.TryInflictFloorDebuff("FD.TEST_DREAD", "ELITE_NEW_3", FloorDebuffEffectKind.Custom, 1));
            Assert.AreEqual(2, elite.PendingFloorDebuffCandidates.Count);

            WinBattle(elite);
            RunBattle.Finish(run, elite);
            Assert.AreEqual(3, run.FloorDebuffs.Count, "서로 다른 3개 층 디버프 정의는 공존");
        }

        [Test]
        public void T10_20_NormalBattleEndKeepsFloorDebuff_FloorTransitionRemovesAllNodeBuffsAndFloorDebuffs_AndIsIdempotent()
        {
            var run = NewRun("T10-20", 2001L, mode: RunMode.FiveFloors);
            Assert.IsTrue(RunPersistentEffects.TryAcquireNodeBuff(run, NodeBuffIds.AllyAtk, FindRngForDuration(3), out var nb, out _));
            Assert.IsTrue(RunPersistentEffects.TryAcquireFloorDebuffFromEvent(run, SchemaInvariants.CrusadePressureId, "EVT_F1", out _, out _));

            // 일반 전투 종료: 층 디버프 유지, 노드 버프도 전투 종료만으로 미차감
            var battle = NewStandaloneBattle(run, NodeKind.Battle);
            WinBattle(battle);
            RunBattle.Finish(run, battle);
            Assert.AreEqual(1, run.FloorDebuffs.Count, "일반 전투 종료 후 층 디버프 유지");
            Assert.AreEqual(1, run.NodeBuffs.Count);
            Assert.AreEqual(3, nb.RemainingNodes);

            // 1층 노드 9(보스) 완료 -> 2층 이동 시 노드 버프(잔여 기간 무관) + 1층 디버프 모두 제거
            run.StageIndex = 8; // F1-N9
            RunFlow.CompleteNode(run);
            Assert.AreEqual(2, run.Floor);
            Assert.AreEqual(0, run.StageIndex);
            Assert.AreEqual(0, run.NodeBuffs.Count, "층 이동 시 잔여 기간과 무관하게 노드 버프 전부 제거");
            Assert.AreEqual(0, run.FloorDebuffs.Count, "층 이동 시 이전 층 디버프 전부 제거");
            Assert.IsFalse(run.IdRegistry.Validate(nb.InstanceId).IsValid);

            // 2층에서 새 디버프 획득 후 1->2층 이동을 중복 호출해도 2층 디버프는 손상되지 않는다
            Assert.IsTrue(RunPersistentEffects.TryAcquireFloorDebuffFromEvent(run, "FD.TEST_F2", "EVT_F2", out _, out _, FloorDebuffEffectKind.Custom, 1));
            int eventsBefore = run.EffectEvents.Count;
            Assert.IsFalse(RunPersistentEffects.ProcessFloorTransition(run, 1, 2), "동일 층 이동 중복 호출은 무효");
            Assert.AreEqual(1, run.FloorDebuffs.Count, "2층 디버프 보호");
            Assert.AreEqual(eventsBefore, run.EffectEvents.Count);
        }

        [Test]
        public void T10_29_BossExclusiveDebuffRemovedOnBattleEnd_BossFloorDebuffSettledThenRemovedOnFloorTransition()
        {
            var run = NewRun("T10-29", 2901L, mode: RunMode.FiveFloors);
            run.StageIndex = 8; // F1-N9 (Boss)
            Assert.AreEqual(NodeKind.Boss, RunMap.KindOf(run));

            var bossBattle = NewStandaloneBattle(run, NodeKind.Boss);
            bossBattle.StartPlayerTurn();

            // 보스 전용 디버프(전투 한정) + 보스 층 디버프(후보) 둘 다 적용
            var bossOnly = bossBattle.ApplyBossExclusiveDebuff("BOSS_SEAL", "P1T0:Seal", expireOnPhaseTransition: true, expireOnPhase: 2);
            var bossOnlyStay = bossBattle.ApplyBossExclusiveDebuff("BOSS_AURA", "P1T1:Aura", expireOnPhaseTransition: false);
            Assert.IsNotNull(bossOnly);
            Assert.IsNotNull(bossOnlyStay);
            Assert.AreEqual(2, bossBattle.ActiveBossDebuffs.Count);

            // 페이즈 전환 만료 조건 확인
            Assert.AreEqual(1, bossBattle.ExpireBossExclusiveDebuffsForPhase(2));
            Assert.AreEqual(1, bossBattle.ActiveBossDebuffs.Count);
            Assert.AreSame(bossOnlyStay, bossBattle.ActiveBossDebuffs[0]);

            // 보스 층 디버프 후보 기록
            Assert.AreEqual(FloorDebuffAcquireResult.Ok,
                bossBattle.TryInflictFloorDebuff(SchemaInvariants.CrusadePressureId, "BOSS_F1_PRESSURE"));

            // 보스전 정상 정산: 보스 전용 디버프는 전투 종료에 제거, 층 디버프는 런에 1회 확정
            WinBattle(bossBattle);
            RunBattle.Finish(run, bossBattle);
            Assert.AreEqual(0, bossBattle.ActiveBossDebuffs.Count, "보스 전용 상태는 전투 종료에 제거 (RD-10 §8)");
            Assert.AreEqual(1, run.FloorDebuffs.Count, "보스전 정상 정산에서 층 디버프 1회 확정 (RD-10 D02)");

            // 이어서 보스 노드 완료 -> 층 이동 경계에서 확정된 층 디버프 전부 제거
            RunFlow.CompleteNode(run);
            Assert.AreEqual(2, run.Floor);
            Assert.AreEqual(0, run.FloorDebuffs.Count, "층 이동에서 확정된 층 디버프 전부 제거");
        }

        [Test]
        public void EmergencyStopAndAbandon_DiscardPendingCandidates_PreserveCheckpointFloorDebuffsAndNodeBuffs()
        {
            var run = NewRun("EMG-026B", 2626L);
            run.StageIndex = 4; // F1-N5 (Elite)
            Assert.IsTrue(RunPersistentEffects.TryAcquireNodeBuff(run, NodeBuffIds.AllyAtk, FindRngForDuration(2), out var nb, out _));
            Assert.IsTrue(RunPersistentEffects.TryAcquireFloorDebuffFromEvent(run, SchemaInvariants.CrusadePressureId, "CHECKPOINT_FD", out var existing, out _));

            // 1) 비상 중단: 세션 신규 후보 폐기, 기존 런 버프/디버프 보존
            var emgBattle = NewStandaloneBattle(run, NodeKind.Elite, seed: 2627);
            emgBattle.StartPlayerTurn();
            Assert.AreEqual(FloorDebuffAcquireResult.Ok,
                emgBattle.TryInflictFloorDebuff("FD.TEST_SESSION_ONLY", "ELITE_EMG_1", FloorDebuffEffectKind.Custom, 1));
            Assert.AreEqual(1, emgBattle.PendingFloorDebuffCandidates.Count);

            emgBattle.Queue.EnqueueTrigger(new EffectAction(BattleActionType.Trigger, "overflow", null) { TriggerDepth = BattleLimits.MaxTriggerDepth + 1 });
            Assert.AreEqual(BattleOutcome.EmergencyStopped, emgBattle.EvaluateOutcome());
            RunBattle.Finish(run, emgBattle);

            Assert.AreEqual(0, emgBattle.PendingFloorDebuffCandidates.Count, "비상 중단 시 세션 후보 폐기");
            Assert.AreEqual(1, run.FloorDebuffs.Count, "진입 체크포인트 기존 디버프만 보존");
            Assert.AreSame(existing, run.FloorDebuffs[0]);
            Assert.AreEqual(2, nb.RemainingNodes, "비상 중단에서 정상 노드 차감 오실행 금지");

            // 2) 전투 포기(Abandon): 세션 신규 후보 폐기, 정상 정산 미실행
            var abandonBattle = NewStandaloneBattle(run, NodeKind.Elite, seed: 2628);
            abandonBattle.StartPlayerTurn();
            Assert.AreEqual(FloorDebuffAcquireResult.Ok,
                abandonBattle.TryInflictFloorDebuff("FD.TEST_ABANDON_ONLY", "ELITE_ABN_1", FloorDebuffEffectKind.Custom, 1));
            RunBattle.Forfeit(run, abandonBattle);
            RunBattle.Finish(run, abandonBattle);
            Assert.AreEqual(1, run.FloorDebuffs.Count, "포기 시 신규 후보 정산 금지");
        }

        // =========================================================================
        // C. 휴식 정화 및 저주 카드 경계 (T10-19, T10-23)
        // =========================================================================

        [Test]
        public void T10_19_RestPurify_QueryZeroRng_NoTargetDisabled_CancelAndInvalidDoNotConsume_ValidRemovesOneAndBlocksDuplicate()
        {
            var run = NewRun("T10-19", 1901L);
            run.StageIndex = 7; // F1-N8 (Rest)
            run.CurrentHp = 50;
            var rng = run.EnsureRngStreams().Get(RngStreamKey.ForNodeBuff(run.Floor, run.StageIndex));
            long rngBefore = rng.ConsumedCount;

            // 대상 없음: 정화 비활성, 다른 휴식 기능(회복)은 선택 가능
            Assert.IsFalse(RunPersistentEffects.CanPurifyAtRest(run));
            var optEmpty = RestFlow.Options(run, _data);
            Assert.IsFalse(optEmpty.CanPurify);
            Assert.IsTrue(optEmpty.CanHeal, "정화 대상이 없어도 회복 등 다른 휴식 기능 선택 가능 (U10-6 A)");
            Assert.AreEqual(rngBefore, rng.ConsumedCount);

            // 층 디버프 2개 보유 (1개는 정화 가능, 1개는 정화 불가) + 다른 층(오염 방지용) 검증
            Assert.IsTrue(RunPersistentEffects.TryAcquireFloorDebuffFromEvent(run, SchemaInvariants.CrusadePressureId, "FD_1", out var purifiable1, out _, purifiable: true));
            Assert.IsTrue(RunPersistentEffects.TryAcquireFloorDebuffFromEvent(run, "FD.TEST_SECOND", "FD_2", out var purifiable2, out _, FloorDebuffEffectKind.Custom, 1, purifiable: true));
            Assert.IsTrue(RunPersistentEffects.TryAcquireFloorDebuffFromEvent(run, "FD.TEST_LOCKED", "FD_3", out var unpurifiable, out _, FloorDebuffEffectKind.Custom, 1, purifiable: false));

            // 후보 조회: RNG 0, 상태 불변, 정화 가능 2개만 반환
            var candidates = RunPersistentEffects.PurifiableFloorDebuffs(run);
            Assert.AreEqual(2, candidates.Count);
            Assert.IsTrue(RunPersistentEffects.CanPurifyAtRest(run));
            Assert.IsTrue(RestFlow.Options(run, _data).CanPurify);
            Assert.AreEqual(rngBefore, rng.ConsumedCount, "정화 후보 조회는 난수를 소비하지 않는다");

            // 취소: 기회 미소비, 대상 유지, RNG 0
            Assert.AreEqual(RestPurifyResult.Cancelled, RunPersistentEffects.CancelRestPurify(run));
            Assert.IsFalse(run.ConsumedRestNodeIds.Contains(run.CurrentNodeId));
            Assert.AreEqual(3, run.FloorDebuffs.Count);
            Assert.AreEqual(rngBefore, rng.ConsumedCount);

            // 무효 대상(없는 시퀀스) / 정화 불가 대상: 실패, 기회 미소비
            Assert.IsFalse(RunPersistentEffects.TryPurifyFloorDebuff(run, 9999, out var badTarget));
            Assert.AreEqual(RestPurifyResult.InvalidTarget, badTarget);
            Assert.IsFalse(run.ConsumedRestNodeIds.Contains(run.CurrentNodeId));

            Assert.IsFalse(RunPersistentEffects.TryPurifyFloorDebuff(run, unpurifiable.InstanceSequence, out var lockedRes));
            Assert.AreEqual(RestPurifyResult.NotPurifiable, lockedRes);
            Assert.IsFalse(run.ConsumedRestNodeIds.Contains(run.CurrentNodeId));
            Assert.AreEqual(3, run.FloorDebuffs.Count);

            // 유효 정화 성공: 대상 1개만 제거 + 휴식 기회 소비 + 나머지 효과 보존 + RNG 0
            Assert.IsTrue(RunPersistentEffects.TryPurifyFloorDebuff(run, purifiable1.InstanceSequence, out var okRes));
            Assert.AreEqual(RestPurifyResult.Ok, okRes);
            Assert.IsTrue(run.ConsumedRestNodeIds.Contains(run.CurrentNodeId), "성공 시 휴식 정화 기회 소비");
            Assert.AreEqual(2, run.FloorDebuffs.Count, "선택한 1개만 제거");
            Assert.IsFalse(run.FloorDebuffs.Contains(purifiable1));
            Assert.IsTrue(run.FloorDebuffs.Contains(purifiable2), "다른 층 디버프 보존");
            Assert.IsTrue(run.FloorDebuffs.Contains(unpurifiable), "비대상 디버프 보존");
            Assert.AreEqual(rngBefore, rng.ConsumedCount, "정화 실행은 난수를 소비하지 않는다");

            // 동일 휴식 노드 중복 정화 시도 차단
            Assert.IsFalse(RunPersistentEffects.CanPurifyAtRest(run));
            Assert.IsFalse(RunPersistentEffects.TryPurifyFloorDebuff(run, purifiable2.InstanceSequence, out var dupRes));
            Assert.AreEqual(RestPurifyResult.RestChoiceAlreadyConsumed, dupRes);
            Assert.AreEqual(2, run.FloorDebuffs.Count);
        }

        [Test]
        public void T10_23_RestPurifyAndBattleCleanse_NeverMoveOrRemoveRunOrBattleCurseCards()
        {
            var run = NewRun("T10-23", 2301L);
            run.StageIndex = 7; // F1-N8 (Rest)
            var runCurse = run.AddCard("CUR_001");
            Assert.IsTrue(RunPersistentEffects.TryAcquireFloorDebuffFromEvent(run, SchemaInvariants.CrusadePressureId, "FD_C", out var fd, out _));
            var deckBefore = run.Deck.Select(c => (c.InstanceId, c.CardId)).ToArray();

            // 1) 저주 카드 정화 시도 거부 + 기회 미소비 + 런 덱 불변
            Assert.IsFalse(RunPersistentEffects.TryPurifyCurseCard(run, runCurse, out var curseRes));
            Assert.AreEqual(RestPurifyResult.CurseCardNotPurifiable, curseRes);
            Assert.IsFalse(run.ConsumedRestNodeIds.Contains(run.CurrentNodeId));
            CollectionAssert.AreEqual(deckBefore, run.Deck.Select(c => (c.InstanceId, c.CardId)).ToArray());

            // 2) 정상 휴식 정화 이후에도 런 저주 카드 위치·인스턴스 불변
            Assert.IsTrue(RunPersistentEffects.TryPurifyFloorDebuff(run, fd.InstanceSequence, out var ok));
            Assert.AreEqual(RestPurifyResult.Ok, ok);
            CollectionAssert.AreEqual(deckBefore, run.Deck.Select(c => (c.InstanceId, c.CardId)).ToArray(), "휴식 정화는 런 저주 카드를 이동·삭제하지 않는다");

            // 3) 전투 상태 제거(Cleanse)도 런 저주 카드와 전투 생성 저주 카드를 이동·삭제하지 않는다
            var battle = NewStandaloneBattle(run, NodeKind.Battle);
            battle.StartPlayerTurn();
            battle.Player.Statuses.Apply(StatusType.Weak, 2, battle);
            var battleCurse = _data.Cards.Get("CUR_001").CreateCard(battle.Player.Deck.NextInstanceId(), upgraded: false);
            battleCurse.BattleCardId = battle.Ids.IssueBattleCard(battleCurse.StaticCardId, battleCurse.InstanceId);
            battle.Player.Deck.AddToHand(battleCurse);
            var battleRunCurse = battle.Player.Deck.DrawPile.Concat(battle.Player.Deck.Hand).Single(c => c.InstanceId == runCurse.InstanceId);
            var runCurseZoneBefore = battleRunCurse.Zone;

            CardEffects.Cleanse(battle.Player, int.MaxValue);
            Assert.AreEqual(0, battle.Player.Statuses.Stacks(StatusType.Weak), "전투 디버프만 제거");
            Assert.AreEqual(CardZone.Hand, battleCurse.Zone, "전투 생성 저주 카드 이동 없음");
            Assert.AreEqual(runCurseZoneBefore, battleRunCurse.Zone, "런 출신 저주 카드 이동 없음");
            CollectionAssert.AreEqual(deckBefore, run.Deck.Select(c => (c.InstanceId, c.CardId)).ToArray());
        }

        // =========================================================================
        // D. 효과 출처 독립성·B04 공식 3종 적용 순서·기존 IMP-026A/026C/075 보존
        // =========================================================================

        [Test]
        public void OfficialNodeBuffsB04_BattleStartOrder_AndEffectSourceIsolationWithStatusAuraAndElementEnhancement()
        {
            var run = NewRun("B04-ISO", 2640L);
            // F1-N1에서 공식 3종 획득 + 층 디버프 1개 보유
            Assert.IsTrue(RunPersistentEffects.TryAcquireNodeBuff(run, NodeBuffIds.PlayerShield, FindRngForDuration(2), out var shieldBuff, out _));
            Assert.IsTrue(RunPersistentEffects.TryAcquireNodeBuff(run, NodeBuffIds.AllyAtk, FindRngForDuration(2), out var atkBuff1, out _));
            Assert.IsTrue(RunPersistentEffects.TryAcquireNodeBuff(run, NodeBuffIds.AllyAtk, FindRngForDuration(3), out var atkBuff2, out _));
            Assert.IsTrue(RunPersistentEffects.TryAcquireNodeBuff(run, NodeBuffIds.FirstCrystal, FindRngForDuration(2), out var crystalBuff, out _));
            Assert.IsTrue(RunPersistentEffects.TryAcquireFloorDebuffFromEvent(run, SchemaInvariants.CrusadePressureId, "FD_ORDER", out _, out _));

            // F1-N1 완료 -> F1-N2 진입 (이제 4개 버프 모두 활성)
            RunFlow.CompleteNode(run);

            var battle = NewStandaloneBattle(run, NodeKind.Battle, seed: 2641);
            var sink = new List<JudgmentEventBatch>();
            battle.Events.Sink = new LambdaSink(sink.Add);

            // 첫 턴 시작: 층 디버프(Vulnerable 1) -> 노드 버프(PlayerShield 4, FirstCrystal +1)
            battle.StartPlayerTurn();
            Assert.AreEqual(1, battle.Player.Statuses.Stacks(StatusType.Vulnerable), "성전 압박 Vulnerable 1 적용");
            Assert.AreEqual(4, battle.Player.Shield, "얇은 장막 플레이어 Shield 4 적용");
            Assert.AreEqual(RuntimePlayer.DefaultMaxCrystal + 1, battle.Player.CurrentCrystal, "여분의 수정 첫 턴 Crystal +1 적용");

            // 전투 시작 상대 순서 검증: FloorDebuff(Vulnerable) -> NodeBuff(NB.PLAYER_SHIELD)
            var turn1Events = sink.SelectMany(b => b.Events).ToList();
            int vulnIdx = turn1Events.FindIndex(e => e.Kind == BattleEventKind.StatusChanged && e.DetailCode != null && e.DetailCode.StartsWith("Vulnerable"));
            int shieldNbIdx = turn1Events.FindIndex(e => e.Kind == BattleEventKind.NodeBuffApplied && e.DetailCode != null && e.DetailCode.StartsWith(NodeBuffIds.PlayerShield));
            Assert.GreaterOrEqual(vulnIdx, 0);
            Assert.Greater(shieldNbIdx, vulnIdx, "RD-10 B04: 층 유지 효과가 노드 버프보다 먼저 적용");

            // 살아 있는 아군 소환 + 독립 ATK 수정치(원소 강화 유사) + 전투 상태(Shield/Burn) 부여
            var ally = new RuntimeMonster("A1", "NEC_MON_001", 10, 2, 0, null);
            Assert.AreEqual(SummonResult.Placed, battle.Field.TrySummonAlly(ally, SlotPosition.Front, battle));
            battle.Queue.Process();
            ally.Attack.AdditiveModifier += 1; // 독립 ATK 증가(예: 원소 강화)
            ally.ElementEnhancement = ElementKind.Fire;
            ally.Statuses.Apply(StatusType.Shield, 5, battle);
            ally.Statuses.Apply(StatusType.Burn, 2, battle);

            // 기본 2 + 독립 1 + NB.ALLY_ATK 2개(+2) = 5
            Assert.AreEqual(5, battle.EffectiveAttack(ally));
            Assert.AreEqual(2, ally.Attack.BaseValue, "NB.ALLY_ATK는 기본 ATK를 바꾸지 않는다");

            // atkBuff1 하나만 제거해도 atkBuff2(+1)·독립 ATK(+1)·원소 강화·Shield·Burn·층 디버프 모두 보존
            Assert.IsTrue(battle.RemoveBattleNodeBuff(atkBuff1.InstanceId));
            Assert.AreEqual(4, battle.EffectiveAttack(ally), "제거한 노드 버프 인스턴스의 +1만 감소");
            Assert.AreEqual(ElementKind.Fire, ally.ElementEnhancement, "원소 강화 보존");
            Assert.AreEqual(5, ally.Shield, "Shield 보존");
            Assert.AreEqual(2, ally.Statuses.Stacks(StatusType.Burn), "전투 상태이상 보존");
            Assert.AreEqual(1, battle.Player.Statuses.Stacks(StatusType.Vulnerable), "층 디버프 유래 상태 보존");

            // 2번째 턴에는 NB.FIRST_CRYSTAL이 다시 지급되지 않는다 (RD-18 §7)
            battle.EndPlayerTurn();
            battle.StartPlayerTurn();
            Assert.AreEqual(RuntimePlayer.DefaultMaxCrystal, battle.Player.CurrentCrystal, "NB.FIRST_CRYSTAL은 첫 턴에만 적용");

            // 전투 중 Vulnerable을 제거해도 런의 층 디버프 인스턴스는 그대로 남는다 (RD-18 §7)
            CardEffects.Cleanse(battle.Player, int.MaxValue);
            Assert.AreEqual(0, battle.Player.Statuses.Stacks(StatusType.Vulnerable));
            Assert.AreEqual(1, run.FloorDebuffs.Count);
        }

        [Test]
        public void NodeBuff_AllyAtk_ReevaluatesForTokenAndDoesNotDoubleApplyOnEvolution()
        {
            var run = NewRun("B04-EVO", 2642L);
            Assert.IsTrue(RunPersistentEffects.TryAcquireNodeBuff(run, NodeBuffIds.AllyAtk, FindRngForDuration(2), out _, out _));
            RunFlow.CompleteNode(run); // F1-N2 진입

            var battle = NewStandaloneBattle(run, NodeKind.Battle, seed: 2643);
            battle.StartPlayerTurn();

            // 토큰에도 적용
            var token = MonsterFactory.Token(5, 2, 0);
            Assert.AreEqual(SummonResult.Placed, battle.Field.TrySummonAlly(token, SlotPosition.Front, battle));
            battle.Queue.Process();
            Assert.AreEqual(3, battle.EffectiveAttack(token), "토큰에도 NB.ALLY_ATK +1 적용");

            // 진화(ChangeDefinition) 후에도 같은 인스턴스가 두 번 더해지지 않는다 (RD-10 B04, RD-18 §7)
            var ally = new RuntimeMonster("A2", "BEA_MON_001", 8, 3, 0, null);
            Assert.AreEqual(SummonResult.Placed, battle.Field.TrySummonAlly(ally, SlotPosition.Middle, battle));
            battle.Queue.Process();
            Assert.AreEqual(4, battle.EffectiveAttack(ally));
            ally.ChangeDefinition("BEA_MON_EVO", 14, 5, 1);
            Assert.AreEqual(6, battle.EffectiveAttack(ally), "진화 후 기본 5 + NB.ALLY_ATK 1 = 6 (중복 가산 0)");
        }

        [Test]
        public void RealRunBattleProductPath_StartForcedRejectsFloorDebuff_EliteBattleSettlesOnce_WrongFloorPurifyRejected()
        {
            var run = NewRun("REAL-PATH-026B", 2650L, mode: RunMode.TwoFloors);
            Assert.IsTrue(RunPersistentEffects.TryAcquireNodeBuff(run, NodeBuffIds.PlayerShield, FindRngForDuration(2), out var nb, out _));
            RunFlow.CompleteNode(run); // F1-N1 -> F1-N2 (nb 활성)

            // 1) RunBattle.StartForced는 일반 전투(NodeKind.Battle)로 취급되어 층 디버프 신규 부여 거부
            var forced = RunBattle.StartForced(run, _data);
            Assert.AreEqual(NodeKind.Battle, forced.BattleNodeKind);
            forced.StartPlayerTurn();
            Assert.AreEqual(4, forced.Player.Shield, "RunBattle.StartForced에서도 활성 노드 버프 적용");
            Assert.AreEqual(FloorDebuffAcquireResult.ForbiddenSource, forced.TryInflictFloorDebuff(SchemaInvariants.CrusadePressureId, "FORCED_BAD"));
            forced.EndBattleCleanup();

            // 2) 실제 Elite 노드(F1-N5)에서 RunBattle.Start -> 층 디버프 부여 -> 승리 -> RunBattle.Finish
            run.StageIndex = 4; // F1-N5 (Elite)
            var elite = RunBattle.Start(run, _data);
            Assert.AreEqual(NodeKind.Elite, elite.BattleNodeKind);
            elite.StartPlayerTurn();
            Assert.AreEqual(FloorDebuffAcquireResult.Ok, elite.TryInflictFloorDebuff(SchemaInvariants.CrusadePressureId, "REAL_ELITE_1"));
            WinBattle(elite);
            RunBattle.Finish(run, elite);
            Assert.AreEqual(1, run.FloorDebuffs.Count);
            var fd = run.FloorDebuffs[0];

            // 3) 다른 층(Floor=2)에 있는 휴식 노드에서 1층 디버프 정화 시도 -> WrongFloor, 기회 미소비
            run.Floor = 2;
            run.StageIndex = 7; // F2-N8 (Rest)
            Assert.IsFalse(RunPersistentEffects.TryPurifyFloorDebuff(run, fd.InstanceSequence, out var wrongFloor));
            Assert.AreEqual(RestPurifyResult.WrongFloor, wrongFloor);
            Assert.IsFalse(run.ConsumedRestNodeIds.Contains(run.CurrentNodeId));
            Assert.AreEqual(1, run.FloorDebuffs.Count);
            Assert.AreEqual(2, nb.RemainingNodes);
        }

        // ---------- 도우미 ----------

        private static BattleRandom FindRngForDuration(int desiredDuration)
        {
            for (int seed = 1; seed < 10000; seed++)
            {
                var probe = new BattleRandom(seed);
                int roll = probe.Next(0, NodeBuffDurationTable.TotalWeight);
                int duration = roll < NodeBuffDurationTable.Weight1Node ? 1
                    : roll < NodeBuffDurationTable.Weight1Node + NodeBuffDurationTable.Weight2Nodes ? 2 : 3;
                if (duration == desiredDuration) return new BattleRandom(seed);
            }
            throw new InvalidOperationException("could not find seed for duration " + desiredDuration);
        }

        private sealed class LambdaSink : IBattleEventSink
        {
            private readonly Action<JudgmentEventBatch> _onSettled;
            public LambdaSink(Action<JudgmentEventBatch> onSettled) => _onSettled = onSettled;
            public void OnJudgmentSettled(JudgmentEventBatch batch) => _onSettled(batch);
        }
    }
}
