using System;
using System.Collections.Generic;
using System.Linq;
using DarkLegion.Core;
using NUnit.Framework;

namespace DarkLegion.Tests.EditMode
{
    /// <summary>
    /// IMP-029B (#177) 노드 및 층 이동 공식 계약 테스트
    /// (`RP-06` F77·F84~90, `RD-10` B01~03·D02~04, `RD-11` §§4·6·7 P01~P03·F01~F03·U11-8~9).
    /// 검증 그룹 G01~G06 및 기존 호환(2층 런·IMP-029A 맵·IMP-030B 유물 소유권)을 검증한다.
    /// </summary>
    [Category("IMP-029B")]
    public class Imp029bNodeFloorProgressionContractTests
    {
        private GameDataLoadResult _data;

        [SetUp]
        public void SetUp()
        {
            _data = GameDataLoader.Load(StageOneBattleSim.Data());
        }

        private static RunState NewFiveFloorRun(string runId = "RUN-029B", long seed = 2902026L, int maxHp = 80)
        {
            var meta = MetaSaveDTO.New();
            meta.UnlockedClasses.Add("ELE");
            meta.UnlockedClasses.Add("BEA");
            meta.UnlockedClasses.Add("HOL");
            var profile = RunStartProfile.FromMeta(meta);
            var start = ClassSelectionFlow.TryStartNewRun(runId, seed, "NEC", profile);
            Assert.IsTrue(start.Started);
            var run = start.Run;
            if (maxHp != 80)
            {
                run.MaxHp = maxHp;
                run.CurrentHp = maxHp;
            }
            return run;
        }

        private static BattleRandom FindRngForDuration(int targetDuration)
        {
            for (int s = 1; s <= 5000; s++)
            {
                var probe = new BattleRandom(s);
                if (NodeBuffDurationTable.RollDuration(probe) == targetDuration)
                    return new BattleRandom(s);
            }
            throw new InvalidOperationException($"duration {targetDuration} seed not found");
        }

        private static void ConfirmAndComplete(RunState run, string effectId = null)
        {
            string nodeId = run.CurrentNodeId;
            Assert.IsTrue(
                RunProgression.TryConfirmNodeEffect(run, run.RunId, nodeId, effectId ?? $"EFF:{nodeId}", out _, out var cs),
                $"effect confirm failed at {nodeId}: {cs}");
            Assert.IsTrue(
                RunProgression.TryCompleteNode(run, run.RunId, nodeId, out var res),
                $"node complete failed at {nodeId}: {res?.Status}");
            Assert.AreEqual(NodeCompleteStatus.Ok, res.Status);
        }

        // =========================================================================
        // G01. 효과 확정(①)과 노드 완료(②) 분리
        // =========================================================================

        [Test]
        public void G01_CompleteRejectedBeforeEffectConfirmed_AndEffectConfirmAloneDoesNotAdvanceNode()
        {
            var run = NewFiveFloorRun("RUN-G01-A", 2901L);
            Assert.IsTrue(RunPersistentEffects.TryAcquireNodeBuff(run, NodeBuffIds.AllyAtk, FindRngForDuration(2), out var buff, out _));

            // 효과 확정 ① 이전 완료 ② 거부 — 진행·방문·충전·버프 전부 불변
            Assert.IsFalse(RunProgression.TryCompleteNode(run, run.RunId, "F1-N1", out var beforeRes));
            Assert.AreEqual(NodeCompleteStatus.EffectNotConfirmed, beforeRes.Status);
            Assert.AreEqual("F1-N1", run.CurrentNodeId);
            Assert.AreEqual(0, run.VisitedNodeIds.Count);
            Assert.AreEqual(0, run.FusionCharge);
            Assert.AreEqual(2, buff.RemainingNodes);

            // 실패·취소된 효과는 ① 확정 불가, 상태 불변
            Assert.IsFalse(RunProgression.TryConfirmNodeEffect(run, run.RunId, "F1-N1", "EFF:FAIL", out _, out var failSt, effectSucceeded: false));
            Assert.AreEqual(NodeEffectConfirmStatus.CancelledOrFailed, failSt);
            Assert.IsFalse(RunProgression.TryCompleteNode(run, run.RunId, "F1-N1", out var afterFailRes));
            Assert.AreEqual(NodeCompleteStatus.EffectNotConfirmed, afterFailRes.Status);

            // ① 효과 확정 성공 — 완료 ②가 자동 실행되지 않으며 위치·방문·충전·버프 불변
            Assert.IsTrue(RunProgression.TryConfirmNodeEffect(run, run.RunId, "F1-N1", "EFF:BATTLE:F1-N1", out var conf, out var okSt, "BattleReward"));
            Assert.AreEqual(NodeEffectConfirmStatus.Ok, okSt);
            Assert.IsNotNull(conf);
            Assert.AreEqual("F1-N1", conf.NodeId);
            Assert.AreEqual("F1-N1", run.CurrentNodeId, "효과 확정 ①만으로 노드가 진행되지 않는다");
            Assert.AreEqual(0, run.VisitedNodeIds.Count);
            Assert.AreEqual(2, buff.RemainingNodes);

            // 동일 효과 ID 재전달은 멱등 거부, 다른 효과 ID 이중 소비도 거부
            Assert.IsFalse(RunProgression.TryConfirmNodeEffect(run, run.RunId, "F1-N1", "EFF:BATTLE:F1-N1", out var sameConf, out var sameSt));
            Assert.AreEqual(NodeEffectConfirmStatus.AlreadyConfirmedSameEffect, sameSt);
            Assert.AreEqual("EFF:BATTLE:F1-N1", sameConf.EffectId);
            Assert.IsFalse(RunProgression.TryConfirmNodeEffect(run, run.RunId, "F1-N1", "EFF:OTHER", out _, out var otherSt));
            Assert.AreEqual(NodeEffectConfirmStatus.AlreadyConfirmedOtherEffect, otherSt);

            // ② 노드 완료 실행 시 정확히 1회 진행
            Assert.IsTrue(RunProgression.TryCompleteNode(run, run.RunId, "F1-N1", out var doneRes));
            Assert.AreEqual(NodeCompleteStatus.Ok, doneRes.Status);
            Assert.AreEqual("F1-N1", doneRes.CompletedNodeId);
            Assert.AreEqual("F1-N2", doneRes.NextNodeId);
            Assert.AreEqual("F1-N2", run.CurrentNodeId);
            CollectionAssert.AreEqual(new[] { "F1-N1" }, run.VisitedNodeIds);
        }

        [Test]
        public void G01_ProductEffectFlows_RewardEventRest_ConfirmStepOneWithoutAutoAdvancingNode()
        {
            var run = NewFiveFloorRun("RUN-G01-PROD", 2902L);

            // 1) RewardFlow.Confirm: 효과① 확정 후 노드 자동 진행 없음 -> 명시적 완료②로 1회 진행
            var reward = RewardFlow.ForBattle(run, NodeKind.Battle, _data);
            Assert.IsTrue(RewardFlow.Confirm(run, reward, cardIndex: null, relicIndex: null));
            Assert.AreEqual("F1-N1", run.CurrentNodeId, "보상 확정이 노드 완료를 자동 실행하지 않는다");
            Assert.IsTrue(RunProgression.TryCompleteNode(run, run.RunId, "F1-N1", out var r1));
            Assert.AreEqual(NodeCompleteStatus.Ok, r1.Status);
            Assert.AreEqual("F1-N2", run.CurrentNodeId);

            // 2) EventFlow.Confirm: 일반 이벤트는 효과① 확정, 강제 전투 이벤트는 완료② 미허용
            run.StageIndex = 2; // F1-N3 (Event)
            var forcedEvt = new EventOutcome
            {
                NodeId = "F1-N3",
                EventId = "EVT_SOUL_PRISON",
                Option = 1,
                ForcedBattle = true
            };
            Assert.IsTrue(EventFlow.Confirm(run, _data, forcedEvt, new EventChoice()));
            Assert.IsFalse(RunProgression.TryCompleteNode(run, run.RunId, "F1-N3", out var forcedBlock));
            Assert.AreEqual(NodeCompleteStatus.EffectNotConfirmed, forcedBlock.Status, "강제 전투 이벤트는 전투·보상 확정 전 완료 불가");

            var normalEvt = new EventOutcome
            {
                NodeId = "F1-N3",
                EventId = "EVT_FORGOTTEN_SHRINE",
                Option = 1,
                HpDelta = 5
            };
            Assert.IsTrue(EventFlow.Confirm(run, _data, normalEvt, new EventChoice()));
            Assert.AreEqual("F1-N3", run.CurrentNodeId);
            Assert.IsTrue(RunProgression.TryCompleteNode(run, run.RunId, "F1-N3", out var r3));
            Assert.AreEqual("F1-N4", r3.NextNodeId);

            // 3) RestFlow.Heal: 효과① 확정 후 명시적 완료②로 진행
            run.StageIndex = 7; // F1-N8 (Rest)
            run.CurrentHp = 50;
            Assert.IsTrue(RestFlow.Heal(run, _data));
            Assert.AreEqual("F1-N8", run.CurrentNodeId);
            Assert.IsTrue(RunProgression.TryCompleteNode(run, run.RunId, "F1-N8", out var r8));
            Assert.AreEqual("F1-N9", r8.NextNodeId);
        }

        // =========================================================================
        // G02. 노드 완료 중복 방지 및 식별자 검증
        // =========================================================================

        [Test]
        public void G02_DuplicatePreviousOtherAndCrossRunCompletions_AreRejectedWithoutDuplicateChargeVisitOrBuffDecrement()
        {
            var run = NewFiveFloorRun("RUN-G02", 2903L);
            // F1-N1, F1-N2 완료 -> F1-N3 도달 (노드 3은 융합 충전 +1 노드)
            ConfirmAndComplete(run); // F1-N1 -> F1-N2
            Assert.IsTrue(RunPersistentEffects.TryAcquireNodeBuff(run, NodeBuffIds.AllyAtk, FindRngForDuration(3), out var buff, out _));
            ConfirmAndComplete(run); // F1-N2 -> F1-N3 (획득 노드라 buff=3 유지)
            Assert.AreEqual("F1-N3", run.CurrentNodeId);
            Assert.AreEqual(0, run.FusionCharge);

            // F1-N3 정상 완료 1회 -> F1-N4, 충전 0->1, buff 3->2
            ConfirmAndComplete(run);
            Assert.AreEqual("F1-N4", run.CurrentNodeId);
            Assert.AreEqual(1, run.FusionCharge);
            Assert.AreEqual(2, buff.RemainingNodes);
            CollectionAssert.AreEqual(new[] { "F1-N1", "F1-N2", "F1-N3" }, run.VisitedNodeIds);

            // 1) 직전 완료 노드(F1-N3) 재요청 거부 -> 충전·방문·버프·위치 불변
            Assert.IsFalse(RunProgression.TryCompleteNode(run, run.RunId, "F1-N3", out var dupRes));
            Assert.AreEqual(NodeCompleteStatus.AlreadyCompleted, dupRes.Status);
            Assert.AreEqual("F1-N4", run.CurrentNodeId);
            Assert.AreEqual(1, run.FusionCharge);
            Assert.AreEqual(2, buff.RemainingNodes);
            Assert.AreEqual(3, run.VisitedNodeIds.Count);

            // 2) 더 이전 노드(F1-N1) 재요청 거부
            Assert.IsFalse(RunProgression.TryCompleteNode(run, run.RunId, "F1-N1", out var prevRes));
            Assert.AreEqual(NodeCompleteStatus.AlreadyCompleted, prevRes.Status);

            // 3) 미래/다른 노드(F1-N5) 요청 거부
            Assert.IsFalse(RunProgression.TryConfirmNodeEffect(run, run.RunId, "F1-N5", "EFF:F1-N5", out _, out var futureEff));
            Assert.AreEqual(NodeEffectConfirmStatus.NodeIdMismatch, futureEff);
            Assert.IsFalse(RunProgression.TryCompleteNode(run, run.RunId, "F1-N5", out var futureComp));
            Assert.AreEqual(NodeCompleteStatus.NodeIdMismatch, futureComp.Status);

            // 4) 다른 런 ID 요청 거부
            Assert.IsFalse(RunProgression.TryConfirmNodeEffect(run, "OTHER-RUN", "F1-N4", "EFF:X", out _, out var runMisEff));
            Assert.AreEqual(NodeEffectConfirmStatus.RunIdMismatch, runMisEff);
            Assert.IsFalse(RunProgression.TryCompleteNode(run, "OTHER-RUN", "F1-N4", out var runMisComp));
            Assert.AreEqual(NodeCompleteStatus.RunIdMismatch, runMisComp.Status);

            // 5) 완료된 노드를 이미 완료 키 집합으로 식별하므로 위치가 되돌아가도 중복 완료 불가
            run.StageIndex = 2; // 인위적으로 F1-N3 좌표 복귀 시도
            Assert.IsFalse(RunProgression.TryCompleteNode(run, run.RunId, "F1-N3", out var tamperRes));
            Assert.AreEqual(NodeCompleteStatus.AlreadyCompleted, tamperRes.Status);
            Assert.AreEqual(1, run.FusionCharge);
            Assert.AreEqual(2, buff.RemainingNodes);
        }

        // =========================================================================
        // G03. 노드 버프 기간 차감 (기존 IMP-026B 재사용 + 임시 최대 HP 버프 만료 보정)
        // =========================================================================

        [Test]
        public void G03_ExistingBuffDecrementsOnce_NewBuffSkippedAtAcquisitionNode_ExpiredBuffOnlyRemoved()
        {
            var run = NewFiveFloorRun("RUN-G03", 2904L);

            // F1-N1에서 b1(기간 1) 획득
            Assert.IsTrue(RunPersistentEffects.TryAcquireNodeBuff(run, NodeBuffIds.AllyAtk, FindRngForDuration(1), out var b1, out _));
            Assert.IsTrue(RunPersistentEffects.TryAcquireFloorDebuffFromEvent(run, SchemaInvariants.CrusadePressureId, "EVT_G03", out _, out _));

            // F1-N1 완료: 획득 노드이므로 b1 미차감 (1 유지), 디버프 영향 없음
            ConfirmAndComplete(run);
            Assert.AreEqual(1, b1.RemainingNodes);
            Assert.AreEqual(1, run.FloorDebuffs.Count);

            // F1-N2에서 b2(기간 2) 추가 획득
            Assert.IsTrue(RunPersistentEffects.TryAcquireNodeBuff(run, NodeBuffIds.FirstCrystal, FindRngForDuration(2), out var b2, out _));

            // F1-N2 완료: b1은 1->0 만료 제거, b2는 획득 노드라 2 유지, 층 디버프 유지
            ConfirmAndComplete(run);
            Assert.IsFalse(run.NodeBuffs.Contains(b1), "만료된 b1만 제거");
            Assert.IsTrue(run.NodeBuffs.Contains(b2), "신규 획득 b2는 유지");
            Assert.AreEqual(2, b2.RemainingNodes);
            Assert.AreEqual(1, run.FloorDebuffs.Count);

            // F1-N2 완료 중복 요청 -> b2 추가 차감 없음
            Assert.IsFalse(RunProgression.TryCompleteNode(run, run.RunId, "F1-N2", out _));
            Assert.AreEqual(2, b2.RemainingNodes);
        }

        // =========================================================================
        // G04 & G05. 층 종료, 지속 효과 제거, 최대 HP 재계산(U11-9) 및 F1~4 완전 회복
        // =========================================================================

        [Test]
        public void G05_U11_9_PermanentAndTemporaryMaxHpRecalculation_NeverHealsOnIncreaseAndClampsExcessOnDecrease()
        {
            var run = NewFiveFloorRun("RUN-U11-9", 2905L, maxHp: 80);

            // 50/80 -> 80->100 -> 50/100 (증가만으로 CurrentHp 증가 금지)
            run.CurrentHp = 50;
            var inc1 = RunProgression.ApplyPermanentMaxHpDelta(run, +20);
            Assert.AreEqual((80, 100, 50, 50, false), (inc1.MaxHpBefore, inc1.MaxHpAfter, inc1.CurrentHpBefore, inc1.CurrentHpAfter, inc1.WasClamped));

            // 80/80 -> 80->100 -> 80/100
            run.CurrentHp = 80;
            RunProgression.ApplyPermanentMaxHpDelta(run, -20); // 80/80 복귀
            var inc2 = RunProgression.ApplyPermanentMaxHpDelta(run, +20);
            Assert.AreEqual((80, 100, 80, 80, false), (inc2.MaxHpBefore, inc2.MaxHpAfter, inc2.CurrentHpBefore, inc2.CurrentHpAfter, inc2.WasClamped));

            // 70/80 -> 80->60 -> 60/60 (초과분만 절삭)
            RunProgression.ApplyPermanentMaxHpDelta(run, -20); // 80
            run.CurrentHp = 70;
            var dec1 = RunProgression.ApplyPermanentMaxHpDelta(run, -20);
            Assert.AreEqual((80, 60, 70, 60, true), (dec1.MaxHpBefore, dec1.MaxHpAfter, dec1.CurrentHpBefore, dec1.CurrentHpAfter, dec1.WasClamped));

            // 40/80 -> 80->60 -> 40/60 (하한 미초과 시 CurrentHp 유지)
            RunProgression.ApplyPermanentMaxHpDelta(run, +20); // 80
            run.CurrentHp = 40;
            var dec2 = RunProgression.ApplyPermanentMaxHpDelta(run, -20);
            Assert.AreEqual((80, 60, 40, 40, false), (dec2.MaxHpBefore, dec2.MaxHpAfter, dec2.CurrentHpBefore, dec2.CurrentHpAfter, dec2.WasClamped));

            // 일반 노드 버프 만료 시 연동된 임시 최대 HP 증가 제거 및 U11-9 상한 보정
            RunProgression.ApplyPermanentMaxHpDelta(run, +20); // 80
            Assert.IsTrue(RunPersistentEffects.TryAcquireNodeBuff(run, "NB.TEMP_MAXHP_TEST", FindRngForDuration(1), out var tempBuff, out _, NodeBuffEffectKind.Custom, 15));
            Assert.IsTrue(RunProgression.TryAddTemporaryMaxHpModifier(run, "TEMP:HP:1", 15, out var tempAdd, tempBuff.InstanceId));
            Assert.AreEqual(95, tempAdd.MaxHpAfter);
            run.CurrentHp = 90;

            ConfirmAndComplete(run); // F1-N1 (획득 노드: 버프 미차감, 90/95 유지)
            Assert.AreEqual((90, 95), (run.CurrentHp, run.MaxHp));

            ConfirmAndComplete(run); // F1-N2 (버프 1->0 만료 -> 임시 +15 제거 -> 95->80, CurrentHp 90->80 보정)
            Assert.AreEqual((80, 80), (run.CurrentHp, run.MaxHp));
        }

        [Test]
        public void G04_G05_Floors1To4Transitions_ClearBuffsDebuffsRecalculateMaxHpWithPermanentDeltaAndFullHealOnce()
        {
            var run = NewFiveFloorRun("RUN-F1-F4", 2906L, maxHp: 80);

            // 영구 최대 HP +12 (80 -> 92; 시작 HP 80 고정 강제 금지 확인)
            RunProgression.ApplyPermanentMaxHpDelta(run, +12);
            Assert.AreEqual(92, run.MaxHp);

            for (int floor = 1; floor <= 4; floor++)
            {
                // 각 층마다 버프·층 디버프·임시 최대 HP 보너스(+10) 부여 후 보스 노드까지 진행
                Assert.IsTrue(RunPersistentEffects.TryAcquireNodeBuff(run, NodeBuffIds.AllyAtk, FindRngForDuration(3), out _, out _));
                Assert.IsTrue(RunPersistentEffects.TryAcquireFloorDebuffFromEvent(run, SchemaInvariants.CrusadePressureId, $"EVT_F{floor}", out _, out _));
                Assert.IsTrue(RunProgression.TryAddTemporaryMaxHpModifier(run, $"FLOOR_TEMP_{floor}", 10, out var addTemp));
                Assert.AreEqual(102, addTemp.MaxHpAfter);

                // 1~8번 노드 진행
                for (int n = 1; n <= 8; n++)
                {
                    ConfirmAndComplete(run);
                }
                Assert.AreEqual(RunState.NodeId(floor, 9), run.CurrentNodeId);

                // 보스전 직후 감소한 HP 상태로 설정 (예: 35/102)
                run.CurrentHp = 35;

                // 보스 노드 9 완료 -> 층 종료·효과 제거·최대 HP 재계산(임시 +10 제거, 영구 +12 유지 = 92)·완전 회복(92/92)·다음 층 노드 1
                string bossNode = run.CurrentNodeId;
                Assert.IsTrue(RunProgression.TryConfirmNodeEffect(run, run.RunId, bossNode, $"BOSS_REWARD:F{floor}", out _, out _));
                Assert.IsTrue(RunProgression.TryCompleteNode(run, run.RunId, bossNode, out var tr));

                Assert.AreEqual(NodeCompleteStatus.Ok, tr.Status);
                Assert.IsTrue(tr.FloorTransitioned);
                Assert.IsTrue(tr.FullHealApplied);
                Assert.IsFalse(tr.RunWon);
                Assert.AreEqual(floor + 1, run.Floor);
                Assert.AreEqual(0, run.StageIndex);
                Assert.AreEqual(RunState.NodeId(floor + 1, 1), run.CurrentNodeId);
                Assert.AreEqual(RunOutcome.InProgress, run.Outcome);
                Assert.AreEqual(0, run.NodeBuffs.Count, $"F{floor}->F{floor + 1} 노드 버프 전부 제거");
                Assert.AreEqual(0, run.FloorDebuffs.Count, $"F{floor}->F{floor + 1} 이전 층 디버프 전부 제거");
                Assert.AreEqual(92, run.MaxHp, $"F{floor}->F{floor + 1} 영구 최대 HP 92 유지, 임시 +10 제거");
                Assert.AreEqual(92, run.CurrentHp, $"F{floor}->F{floor + 1} 재계산된 최대 HP 92까지 완전 회복");
                CollectionAssert.Contains(run.MetaProgress.ClearedFloors, floor);

                // 같은 보스 노드 완료 중복 호출 거부 (효과·회복·층 이동 재실행 금지)
                run.CurrentHp = 60;
                Assert.IsFalse(RunProgression.TryCompleteNode(run, run.RunId, bossNode, out var dupTr));
                Assert.AreEqual(NodeCompleteStatus.AlreadyCompleted, dupTr.Status);
                Assert.AreEqual(floor + 1, run.Floor);
                Assert.AreEqual(60, run.CurrentHp, "중복 층 이동으로 회복 재실행 금지");
            }
        }

        // =========================================================================
        // G06. 5층 종료 및 최종 승리 (6층 없음, 층 이동 회복 없음, 종료 후 진행 차단)
        // =========================================================================

        [Test]
        public void G06_Floor5BossCompletion_WinsRunWithoutFloor6OrFullHeal_AndBlocksFurtherProgression()
        {
            var run = NewFiveFloorRun("RUN-F5-WIN", 2907L, maxHp: 80);

            // F1~F4 완료 + F5 N1~N8 완료 (총 44노드)
            for (int i = 0; i < 44; i++)
            {
                ConfirmAndComplete(run);
            }
            Assert.AreEqual("F5-N9", run.CurrentNodeId);
            Assert.AreEqual(5, run.Floor);

            // 5층 보스전 직후 HP 41/80
            run.CurrentHp = 41;
            int transitionKeysBefore = run.CompletedFloorTransitionKeys.Count;

            Assert.IsTrue(RunProgression.TryConfirmNodeEffect(run, run.RunId, "F5-N9", "BOSS_F5_CLEAR", out _, out _));
            Assert.IsTrue(RunProgression.TryCompleteNode(run, run.RunId, "F5-N9", out var winRes));

            Assert.AreEqual(NodeCompleteStatus.Ok, winRes.Status);
            Assert.IsTrue(winRes.RunWon);
            Assert.IsFalse(winRes.FloorTransitioned, "5층 종료는 6층 이동 없음");
            Assert.IsFalse(winRes.FullHealApplied, "5층 종료는 층 이동 완전 회복 없음");
            Assert.AreEqual(RunOutcome.Victory, run.Outcome);
            Assert.AreEqual(5, run.Floor, "F6 생성 금지");
            Assert.AreEqual("F5-N9", run.CurrentNodeId);
            Assert.AreEqual(41, run.CurrentHp, "5층 최종 승리 시 층 이동 회복 없음");
            Assert.AreEqual(45, run.VisitedNodeIds.Count);
            Assert.AreEqual(transitionKeysBefore, run.CompletedFloorTransitionKeys.Count);

            // 종료 후 추가 완료/효과 확정 전부 거부
            Assert.IsFalse(RunProgression.TryCompleteNode(run, run.RunId, "F5-N9", out var afterWin));
            Assert.AreEqual(NodeCompleteStatus.RunNotInProgress, afterWin.Status);
            Assert.IsFalse(RunProgression.TryConfirmNodeEffect(run, run.RunId, "F5-N9", "AFTER", out _, out var afterEff));
            Assert.AreEqual(NodeEffectConfirmStatus.RunNotInProgress, afterEff);
            Assert.Throws<InvalidOperationException>(() => RunFlow.CompleteNode(run));
        }

        // =========================================================================
        // 호환성 및 병렬 경계 보존 (레거시 2층 런, IMP-029A 맵, IMP-030B 유물 소유권)
        // =========================================================================

        [Test]
        public void Compatibility_LegacyTwoFloorRun_AndImp029aMapAndImp030bRelicOwnership_ArePreserved()
        {
            // 1) 레거시 2층 런: F1->F2 이동 후 F2-N9 승리(F3 없음, 회복 없음)
            var twoFloor = RunFlow.NewRun("RUN-2F", 2908L, "NEC", 80, StageOneBattleSim.NecStartDeck, new[] { "REL_BLOOD_CHALICE" }, mode: RunMode.TwoFloors);
            for (int i = 0; i < 8; i++) RunFlow.CompleteNode(twoFloor);
            twoFloor.CurrentHp = 45;
            RunFlow.CompleteNode(twoFloor); // F1-N9 -> F2-N1
            Assert.AreEqual((2, 0, "F2-N1", 80), (twoFloor.Floor, twoFloor.StageIndex, twoFloor.CurrentNodeId, twoFloor.CurrentHp));
            for (int i = 0; i < 8; i++) RunFlow.CompleteNode(twoFloor);
            twoFloor.CurrentHp = 33;
            RunFlow.CompleteNode(twoFloor); // F2-N9 Victory (no heal)
            Assert.AreEqual((RunOutcome.Victory, 2, 33, 18), (twoFloor.Outcome, twoFloor.Floor, twoFloor.CurrentHp, twoFloor.VisitedNodeIds.Count));

            // 2) IMP-029A 신규 맵 불변성 + IMP-030B 유물 소유권/지급 키 보존
            var run5 = NewFiveFloorRun("RUN-5F-COMPAT", 2909L);
            var mapBefore = run5.Map.Nodes.Select(n => $"{n.Floor}:{n.Position}:{n.Kind}").ToArray();
            Assert.IsTrue(run5.TryAcquireRelic(RelicIds.NormalBoneCharm, RelicAcquireChannel.EliteReward, out var relicRec, out var relicStatus, "COMPAT:RELIC:1"));
            Assert.AreEqual(RelicAcquireStatus.Ok, relicStatus);

            // 층 이동 진행 후에도 맵 배치·유물 소유권·지급 키 그대로 보존
            for (int i = 0; i < 9; i++) ConfirmAndComplete(run5);
            Assert.AreEqual("F2-N1", run5.CurrentNodeId);
            CollectionAssert.AreEqual(mapBefore, run5.Map.Nodes.Select(n => $"{n.Floor}:{n.Position}:{n.Kind}").ToArray(), "IMP-029A 맵 불변성 유지");
            Assert.IsTrue(run5.HasRelic(RelicIds.NormalBoneCharm));
            Assert.IsTrue(run5.OwnedRelicRecords.Any(r => r.InstanceId == relicRec.InstanceId));
            Assert.IsTrue(run5.HasAppliedRelicGrantKey("COMPAT:RELIC:1"));
        }
    }
}
