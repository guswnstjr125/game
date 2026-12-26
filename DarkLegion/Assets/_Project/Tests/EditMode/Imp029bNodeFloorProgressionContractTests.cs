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
    [Category("IMP_029B")]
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

            // 2) OfficialEventFlow.Select: 강제 전투 이벤트는 완료② 미허용; 일반 이벤트는 효과① 확정 후 완료②
            int evtPos1 = Enumerable.Range(1, RunMap.NodesPerFloor).First(p => run.Map.KindAt(1, p) == NodeKind.Event);
            run.StageIndex = evtPos1 - 1;
            string evtNode1 = run.CurrentNodeId;
            run.NodeEventIds[evtNode1] = "EVT_SOUL_PRISON";
            Assert.IsTrue(OfficialEventFlow.Enter(run, _data, run.RunId, evtNode1).Ok);
            var forcedSel = OfficialEventFlow.Select(run, _data, new OfficialEventRequest { RunId = run.RunId, NodeId = evtNode1, Option = 1 });
            Assert.IsTrue(forcedSel.Ok);
            Assert.IsTrue(forcedSel.NeedsSpecialBattle);
            Assert.IsFalse(RunProgression.TryCompleteNode(run, run.RunId, evtNode1, out var forcedBlock));
            Assert.AreEqual(NodeCompleteStatus.EffectNotConfirmed, forcedBlock.Status, "강제 전투 이벤트는 전투·보상 확정 전 완료 불가");

            // 강제 전투 보상 확정 후에는 완료② 허용
            var forcedReward = RewardFlow.ForBattle(run, NodeKind.Battle, _data);
            Assert.IsTrue(RewardFlow.Confirm(run, forcedReward, cardIndex: null, relicIndex: null));
            Assert.IsTrue(RunProgression.TryCompleteNode(run, run.RunId, evtNode1, out var rEvt1));
            Assert.AreEqual(RunState.NodeId(1, evtPos1 + 1), rEvt1.NextNodeId);

            // 일반 이벤트 노드에서 효과① 확정 후 완료②
            var normalRun = NewFiveFloorRun("RUN-G01-EVT-NORM", 29021L);
            int evtPos2 = Enumerable.Range(1, RunMap.NodesPerFloor).First(p => normalRun.Map.KindAt(1, p) == NodeKind.Event);
            normalRun.StageIndex = evtPos2 - 1;
            string evtNode2 = normalRun.CurrentNodeId;
            normalRun.NodeEventIds[evtNode2] = "EVT_FORGOTTEN_SHRINE";
            normalRun.CurrentHp = 50;
            Assert.IsTrue(OfficialEventFlow.Enter(normalRun, _data, normalRun.RunId, evtNode2).Ok);
            Assert.IsTrue(OfficialEventFlow.Select(normalRun, _data, new OfficialEventRequest { RunId = normalRun.RunId, NodeId = evtNode2, Option = 1 }).Ok);
            Assert.AreEqual(evtNode2, normalRun.CurrentNodeId);
            Assert.IsTrue(RunProgression.TryCompleteNode(normalRun, normalRun.RunId, evtNode2, out var rEvt2));
            Assert.AreEqual(RunState.NodeId(1, evtPos2 + 1), rEvt2.NextNodeId);

            // 3) 공식 휴식 회복(OfficialRestFlow.TryHeal): 효과① 확정 후 명시적 완료②로 진행 (RD-11 §5·P03)
            run.StageIndex = 7; // F1-N8 (Rest)
            run.CurrentHp = 50;
            Assert.IsTrue(OfficialRestFlow.TryEnterOrGetSession(run, run.RunId, "F1-N8", out var restSes, out _));
            Assert.IsTrue(OfficialRestFlow.TryHeal(run, run.RunId, "F1-N8", restSes.SessionId, out _, out _));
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

        // =========================================================================
        // PM 추가 검증 CHECK-01 ~ CHECK-04 확정 결함 재발 방지 계약 테스트
        // =========================================================================

        [Test]
        public void Check01_RealProductCompletionPaths_RejectHpZeroUnconfirmedStaleAndDuplicateCallbacks()
        {
            // 1) HP 0 상태에서는 효과 확정·노드 완료·레거시 완료 모두 거부 (1~4층 보스 이동으로 부활 금지)
            var hpZeroRun = NewFiveFloorRun("RUN-CHK01-HP0", 2910L);
            hpZeroRun.StageIndex = 8; // F1-N9 (Boss)
            Assert.IsTrue(RunProgression.TryConfirmNodeEffect(hpZeroRun, hpZeroRun.RunId, "F1-N9", "EFF:BEFORE_ZERO", out _, out _));
            hpZeroRun.CurrentHp = 0;

            Assert.IsFalse(RunProgression.TryCompleteNode(hpZeroRun, hpZeroRun.RunId, "F1-N9", out var hp0Res), "HP 0 런은 완료 및 층 이동 부활 불가");
            Assert.AreEqual(NodeCompleteStatus.RunNotInProgress, hp0Res.Status);
            Assert.AreEqual(1, hpZeroRun.Floor);
            Assert.AreEqual("F1-N9", hpZeroRun.CurrentNodeId);
            Assert.AreEqual(0, hpZeroRun.CurrentHp);
            Assert.Throws<InvalidOperationException>(() => RunFlow.CompleteNode(hpZeroRun), "레거시 CompleteNode도 HP 0 부활 차단");

            // 2) OfficialShopFlow.TryLeaveShop + TryCompleteNode: 엄격 완료 1회, 중복 Leave 거부 및 다음 노드 미진행
            var shopRun = NewFiveFloorRun("RUN-CHK01-SHOP", 2911L);
            shopRun.Floor = 2;
            shopRun.StageIndex = 5; // F2-N6 (Shop)
            var shopCards = new RewardCardCatalog();
            shopCards.Add(new RewardCardDefinition("NEC_SKL_001", "COM", RewardCardScope.CommonObtainable));
            var shopRelics = RelicCatalog.CreateOfficial();
            Assert.IsTrue(OfficialShopFlow.TryEnterOrGetVisit(shopRun, shopRun.RunId, "F2-N6", shopCards, shopRelics, out var shopVisit, out _));
            Assert.IsTrue(OfficialShopFlow.TryLeaveShop(shopRun, shopRun.RunId, "F2-N6", shopVisit.VisitId, out _));
            Assert.IsTrue(RunProgression.TryCompleteNode(shopRun, shopRun.RunId, "F2-N6", out _));
            Assert.AreEqual("F2-N7", shopRun.CurrentNodeId);
            Assert.IsTrue(shopRun.IsNodeCompleted("F2-N6"));
            Assert.IsFalse(OfficialShopFlow.TryLeaveShop(shopRun, shopRun.RunId, "F2-N6", shopVisit.VisitId, out _), "상점 종료 중복 호출은 다음 노드를 완료하지 않는다");
            Assert.AreEqual("F2-N7", shopRun.CurrentNodeId);
            Assert.AreEqual(1, shopRun.VisitedNodeIds.Count(id => id == "F2-N6"));

            // 3) SaveFileStore.ConfirmRewardAndPersist: 이전 노드 스테일 보상 체크포인트 재실행 거부
            var storeRun = NewFiveFloorRun("RUN-CHK01-STORE", 2912L);
            var reward1 = RewardFlow.ForBattle(storeRun, NodeKind.Battle, _data);
            var staleSave = SaveJson.Read(SaveJson.Write(RunSave.CaptureRewardPending(storeRun, reward1)));
            var store = new SaveFileStore("save", new InMemoryFs());
            Assert.IsTrue(store.SaveRun(staleSave));
            Assert.IsTrue(store.ConfirmRewardAndPersist(staleSave, cardIndex: null, relicIndex: null));
            var afterFirst = store.LoadRun();
            Assert.AreEqual("F1-N2", afterFirst.Map.CurrentNodeId);
            // 동일 staleSave 재제출은 실패하고 F1-N2를 건드리지 않는다
            Assert.IsFalse(store.ConfirmRewardAndPersist(staleSave, cardIndex: null, relicIndex: null));
            Assert.AreEqual("F1-N2", store.LoadRun().Map.CurrentNodeId);
        }

        [Test]
        public void Check02_RestRewardEvent_PreventDuplicateEffectsCrossRestChoiceBypassAndForcedBattleBypassAtomically()
        {
            // 1) 휴식 경로(5층 공식 런): 동일 노드 중복 선택·교차(회복<->버프<->정화)·레거시 강화/회복·비휴식 노드 차단, 실패 후 재선택 허용
            var restRun = NewFiveFloorRun("RUN-CHK02-REST", 2913L);
            restRun.CurrentHp = 40;
            // 비휴식 노드(F1-N1)에서 공식 휴식 거부
            Assert.IsFalse(OfficialRestFlow.TryEnterOrGetSession(restRun, restRun.RunId, "F1-N1", out _, out _), "비휴식 노드에서는 공식 휴식 거부");
            Assert.AreEqual(40, restRun.CurrentHp);

            // 휴식 노드(F1-N8) 진입: 가득 찬 HP로 회복 실패 후에도 기회는 소비되지 않아 공식 버프 선택 가능
            restRun.StageIndex = 7; // F1-N8 (Rest)
            restRun.CurrentHp = restRun.MaxHp;
            Assert.IsTrue(OfficialRestFlow.TryEnterOrGetSession(restRun, restRun.RunId, "F1-N8", out var chkRestSes, out _));
            Assert.IsFalse(OfficialRestFlow.TryHeal(restRun, restRun.RunId, "F1-N8", chkRestSes.SessionId, out _, out _), "최대 HP 회복 실패는 기회를 소비하지 않는다");
            Assert.IsFalse(restRun.HasConfirmedNodeEffect("F1-N8"));
            Assert.IsTrue(OfficialRestFlow.TryAcquireBuff(restRun, restRun.RunId, "F1-N8", chkRestSes.SessionId, NodeBuffIds.AllyAtk, out _, out _));
            Assert.AreEqual(1, restRun.NodeBuffs.Count);

            // 버프 선택 후 동일 휴식 노드에서 추가 버프·회복·정화 모두 거부
            restRun.CurrentHp = 40;
            Assert.IsTrue(RunPersistentEffects.TryAcquireFloorDebuffFromEvent(restRun, SchemaInvariants.CrusadePressureId, "CHK02_FD", out var fd, out _));
            Assert.IsFalse(OfficialRestFlow.TryAcquireBuff(restRun, restRun.RunId, "F1-N8", chkRestSes.SessionId, NodeBuffIds.FirstCrystal, out _, out _), "버프 선택 후 추가 버프 거부");
            Assert.IsFalse(OfficialRestFlow.TryHeal(restRun, restRun.RunId, "F1-N8", chkRestSes.SessionId, out _, out _), "버프 선택 후 공식 회복 거부");
            Assert.AreEqual(40, restRun.CurrentHp);
            Assert.IsFalse(RunPersistentEffects.TryPurifyFloorDebuff(restRun, fd.InstanceSequence, out var purifyRes), "버프 선택 후 정화 거부");
            Assert.AreEqual(RestPurifyResult.RestChoiceAlreadyConsumed, purifyRes);

            // 별도 휴식 노드에서 정화 성공 -> ① 기록 및 완료② 허용, 정화 후 회복 거부
            var purifyRun = NewFiveFloorRun("RUN-CHK02-PURIFY", 2914L);
            purifyRun.StageIndex = 7; // F1-N8 (Rest)
            purifyRun.CurrentHp = 40;
            Assert.IsTrue(RunPersistentEffects.TryAcquireFloorDebuffFromEvent(purifyRun, SchemaInvariants.CrusadePressureId, "CHK02_FD2", out var fd2, out _));
            Assert.IsTrue(OfficialRestFlow.TryEnterOrGetSession(purifyRun, purifyRun.RunId, "F1-N8", out var purSes, out _));
            Assert.IsTrue(OfficialRestFlow.TryPurifyFloorDebuff(purifyRun, purifyRun.RunId, "F1-N8", purSes.SessionId, fd2.InstanceSequence, out _, out _));
            Assert.IsFalse(OfficialRestFlow.TryHeal(purifyRun, purifyRun.RunId, "F1-N8", purSes.SessionId, out _, out _), "정화 후 회복 거부");
            Assert.AreEqual(40, purifyRun.CurrentHp);
            Assert.IsTrue(RunProgression.TryCompleteNode(purifyRun, purifyRun.RunId, "F1-N8", out var afterPurify), "정화 성공 후 완료② 허용");
            Assert.AreEqual("F1-N9", afterPurify.NextNodeId);

            // 2) 보상 경로: 동일 노드 서로 다른 PendingReward 중복 확정 차단
            var rewardRun = NewFiveFloorRun("RUN-CHK02-REW", 2915L);
            var r1 = RewardFlow.ForBattle(rewardRun, NodeKind.Battle, _data);
            var r2 = RewardFlow.ForBattle(rewardRun, NodeKind.Battle, _data);
            Assert.IsTrue(RewardFlow.Confirm(rewardRun, r1, cardIndex: null, relicIndex: null));
            int goldAfterR1 = rewardRun.Gold;
            Assert.IsFalse(RewardFlow.Confirm(rewardRun, r2, cardIndex: 0, relicIndex: null), "동일 노드 두 번째 PendingReward 확정 거부");
            Assert.IsFalse(r2.Confirmed);
            Assert.AreEqual(goldAfterR1, rewardRun.Gold);

            // 3) 이벤트 경로: 동일 노드 중복 이벤트 확정 및 강제 전투 미완료 상태 우회 차단
            var evtRun = NewFiveFloorRun("RUN-CHK02-EVT", 2916L);
            int chkEvtPos = Enumerable.Range(1, RunMap.NodesPerFloor).First(p => evtRun.Map.KindAt(1, p) == NodeKind.Event);
            evtRun.StageIndex = chkEvtPos - 1;
            string chkEvtNode = evtRun.CurrentNodeId;
            evtRun.NodeEventIds[chkEvtNode] = "EVT_SOUL_PRISON";
            Assert.IsTrue(OfficialEventFlow.Enter(evtRun, _data, evtRun.RunId, chkEvtNode).Ok);
            Assert.IsTrue(OfficialEventFlow.Select(evtRun, _data, new OfficialEventRequest { RunId = evtRun.RunId, NodeId = chkEvtNode, Option = 1 }).Ok);
            evtRun.CurrentHp = 50;
            Assert.IsFalse(OfficialEventFlow.Select(evtRun, _data, new OfficialEventRequest { RunId = evtRun.RunId, NodeId = chkEvtNode, Option = 2 }).Ok,
                "강제 전투 대기 중 타 이벤트 선택지 우회 거부");
            Assert.AreEqual(50, evtRun.CurrentHp);
        }

        [Test]
        public void Check03_MaxHpRecalculation_HandlesNon80BaselineMin1InvalidBuffAndRetiredModifierIds()
        {
            var run = NewFiveFloorRun("RUN-CHK03", 2917L, maxHp: 65);
            run.CurrentHp = 50;

            // 반복 재계산에도 값 누적 없음 & 시작 HP 65 보존
            for (int i = 0; i < 3; i++)
            {
                var rec = RunProgression.RecalculateEffectiveMaxHp(run);
                Assert.AreEqual((65, 65, 50, 50), (rec.MaxHpBefore, rec.MaxHpAfter, rec.CurrentHpBefore, rec.CurrentHpAfter));
            }

            // 존재하지 않는 버프 인스턴스 ID에 연결된 임시 수정치 거부
            var fakeBuffId = new RunInstanceId(new RunLifetimeId(run.RunId), RunInstanceKind.NodeBuff, 999);
            Assert.IsFalse(RunProgression.TryAddTemporaryMaxHpModifier(run, "TEMP:BAD_BUFF", 10, out _, fakeBuffId), "존재하지 않는 버프 연결 수정치 거부");
            Assert.AreEqual(65, run.MaxHp);

            // 만료된 임시 수정치 ID 재적용 차단
            Assert.IsTrue(RunPersistentEffects.TryAcquireNodeBuff(run, "NB.TEMP_CHK03", FindRngForDuration(1), out var nb, out _, NodeBuffEffectKind.Custom, 10));
            Assert.IsTrue(RunProgression.TryAddTemporaryMaxHpModifier(run, "TEMP:RETIRE_ME", 10, out var added, nb.InstanceId));
            Assert.AreEqual(75, added.MaxHpAfter);
            ConfirmAndComplete(run); // F1-N1 (획득 노드: 유지)
            ConfirmAndComplete(run); // F1-N2 (버프 만료 -> 수정치 제거 및 폐기)
            Assert.AreEqual(65, run.MaxHp);
            Assert.IsFalse(RunProgression.TryAddTemporaryMaxHpModifier(run, "TEMP:RETIRE_ME", 10, out _), "만료된 수정치 ID 재적용 금지");
            Assert.AreEqual(65, run.MaxHp);

            // 최소 최대 HP 1 보장 및 U11-9 상한 보정
            var minRes = RunProgression.ApplyPermanentMaxHpDelta(run, -999);
            Assert.AreEqual(1, minRes.MaxHpAfter);
            Assert.AreEqual(1, minRes.CurrentHpAfter);
            Assert.IsTrue(minRes.WasClamped);
        }

        [Test]
        public void Check04_SaveRestoreCompatibility_HydratesCompletedNodesFloorTransitionsAndMaxHpBaseline()
        {
            var run = NewFiveFloorRun("RUN-CHK04", 2918L, maxHp: 80);
            RunProgression.ApplyPermanentMaxHpDelta(run, +12); // 92
            Assert.IsTrue(run.TryAcquireRelic(RelicIds.NormalBoneCharm, RelicAcquireChannel.EliteReward, out _, out _, "CHK04:RELIC"));

            // 1층 전체(F1-N1..F1-N9) 완료 -> F2-N1 진입 (92/92)
            for (int i = 0; i < 9; i++) ConfirmAndComplete(run);
            Assert.AreEqual(("F2-N1", 92, 92), (run.CurrentNodeId, run.MaxHp, run.CurrentHp));
            run.CurrentHp = 60;

            // 기존 저장 스키마로 캡처 -> JSON 왕복 -> 복원
            var json = SaveJson.Write(RunSave.Capture(run, RunSavePhase.Map));
            var restored = RunSave.Restore(SaveJson.Read(json));

            // 1) 복원된 MaxHp(92)가 기준값으로 초기화되어 중복 합산되지 않는다
            var recalc = RunProgression.RecalculateEffectiveMaxHp(restored);
            Assert.AreEqual((92, 92, 60, 60), (recalc.MaxHpBefore, recalc.MaxHpAfter, recalc.CurrentHpBefore, recalc.CurrentHpAfter));
            var plus8 = RunProgression.ApplyPermanentMaxHpDelta(restored, +8);
            Assert.AreEqual(100, plus8.MaxHpAfter, "복원된 MaxHp(92) + 8 = 100 (중복 합산 없음)");
            Assert.AreEqual(60, plus8.CurrentHpAfter);

            // 2) 기존 VisitedNodeIds가 완료 키로 복원되어 이전 노드 재완료 차단
            Assert.IsTrue(restored.IsNodeCompleted("F1-N1"));
            Assert.IsTrue(restored.IsNodeCompleted("F1-N9"));
            Assert.IsFalse(RunProgression.TryCompleteNode(restored, restored.RunId, "F1-N9", out var replayBoss));
            Assert.AreEqual(NodeCompleteStatus.AlreadyCompleted, replayBoss.Status);

            // 3) 기존 층 이동(1->2) 키가 복원되어 중복 층 이동/디버프 삭제 차단
            Assert.IsTrue(RunPersistentEffects.TryAcquireFloorDebuffFromEvent(restored, "FD.F2_KEEP", "EVT_F2", out _, out _, FloorDebuffEffectKind.Custom, 1));
            Assert.IsFalse(RunPersistentEffects.ProcessFloorTransition(restored, 1, 2), "복원 후 이전 층 이동 중복 실행 차단");
            Assert.AreEqual(1, restored.FloorDebuffs.Count);

            // 4) 복원 후 현재 노드(F2-N1) 정상 진행 가능 및 보유 유물 재획득 차단 유지
            ConfirmAndComplete(restored);
            Assert.AreEqual("F2-N2", restored.CurrentNodeId);
            Assert.IsFalse(restored.TryAcquireRelic(RelicIds.NormalBoneCharm, RelicAcquireChannel.Shop, out _, out var dupRelic));
            Assert.AreEqual(RelicAcquireStatus.AlreadyOwned, dupRelic);
        }

        [Test]
        public void Check04_SaveFileStoreCheckpoints_EventAndRestContinueWorkWithStrictProgression()
        {
            var store = new SaveFileStore("save", new InMemoryFs());

            // 1) 이벤트 결과 체크포인트 복원 후 ContinueEventAndPersist 1회 진행 및 중복 거부
            var evtRun = NewFiveFloorRun("RUN-CHK04-EVT", 2919L);
            int saveEvtPos = Enumerable.Range(1, RunMap.NodesPerFloor).First(p => evtRun.Map.KindAt(1, p) == NodeKind.Event);
            evtRun.StageIndex = saveEvtPos - 1;
            string saveEvtNode = evtRun.CurrentNodeId;
            evtRun.NodeEventIds[saveEvtNode] = "EVT_FORGOTTEN_SHRINE";
            evtRun.CurrentHp = 50;
            Assert.IsTrue(OfficialEventFlow.Enter(evtRun, _data, evtRun.RunId, saveEvtNode).Ok);
            Assert.IsTrue(OfficialEventFlow.Select(evtRun, _data, new OfficialEventRequest { RunId = evtRun.RunId, NodeId = saveEvtNode, Option = 1 }).Ok);
            var evtPending = new EventPendingDTO
            {
                NodeId = saveEvtNode,
                EventId = "EVT_FORGOTTEN_SHRINE",
                Phase = EventScreenPhase.Result,
                Outcome = new EventOutcome { NodeId = saveEvtNode, EventId = "EVT_FORGOTTEN_SHRINE", Option = 1, Confirmed = true },
                Choice = new EventChoice(),
                Result = new EventScreenResult { NodeId = saveEvtNode, EventId = "EVT_FORGOTTEN_SHRINE", Option = 1, HpBefore = 50, HpAfter = evtRun.CurrentHp, MaxHpBefore = evtRun.MaxHp, MaxHpAfter = evtRun.MaxHp, RunOutcome = RunOutcome.InProgress }
            };
            Assert.IsTrue(store.SaveEventResult(evtRun, evtPending));
            var evtSave = store.LoadRun();
            Assert.IsTrue(store.ContinueEventAndPersist(evtSave));
            Assert.AreEqual(RunState.NodeId(1, saveEvtPos + 1), store.LoadRun().Map.CurrentNodeId);
            Assert.IsFalse(store.ContinueEventAndPersist(evtSave), "스테일 이벤트 체크포인트 재실행 거부");

            // 2) 휴식 결과 체크포인트 복원 후 ContinueRestAndPersist 1회 진행 및 중복 거부
            var restRun = NewFiveFloorRun("RUN-CHK04-REST", 2920L);
            restRun.StageIndex = 7; // F1-N8
            restRun.CurrentHp = 50;
            Assert.IsTrue(OfficialRestFlow.TryEnterOrGetSession(restRun, restRun.RunId, "F1-N8", out var saveRestSes, out _));
            Assert.IsTrue(OfficialRestFlow.TryHeal(restRun, restRun.RunId, "F1-N8", saveRestSes.SessionId, out _, out _));
            var restResult = new RestScreenResult { NodeId = "F1-N8", Healed = true, HpBefore = 50, HpAfter = restRun.CurrentHp, MaxHp = restRun.MaxHp };
            Assert.IsTrue(store.SaveRestResult(restRun, restResult));
            var restSave = store.LoadRun();
            Assert.IsTrue(store.ContinueRestAndPersist(restSave));
            Assert.AreEqual("F1-N9", store.LoadRun().Map.CurrentNodeId);
            Assert.IsFalse(store.ContinueRestAndPersist(restSave), "스테일 휴식 체크포인트 재실행 거부");
        }

        private sealed class InMemoryFs : ISaveFileSystem
        {
            private readonly Dictionary<string, string> _files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            public void CreateDirectory(string path) { }
            public bool Exists(string path) => _files.ContainsKey(path);
            public string ReadAllText(string path) => _files[path];
            public void WriteAllText(string path, string contents) => _files[path] = contents;
            public void Move(string source, string destination) { _files[destination] = _files[source]; _files.Remove(source); }
            public void Replace(string source, string destination) { _files[destination] = _files[source]; _files.Remove(source); }
            public void Delete(string path) => _files.Remove(path);
            public string[] GetFiles(string path, string pattern) => _files.Keys.ToArray();
        }
    }
}
