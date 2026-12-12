using System;
using System.Collections.Generic;
using System.Linq;
using DarkLegion.Core;
using NUnit.Framework;

namespace DarkLegion.Tests.EditMode
{
    /// <summary>
    /// IMP-032B (#182) 휴식·버프·정화 공식 계약 테스트
    /// (`RD-11` §§4~5 U11-5~7·U11-9~10·PM-01~03, `RD-10` B01~B04·D01~D04, `IMP-026B`, `IMP-029B`).
    /// CHECK-01 ~ CHECK-06 및 필수 검증 항목을 검증한다.
    /// </summary>
    [Category("IMP-032B")]
    public class Imp032bRestSystemContractTests
    {
        private GameDataLoadResult _data;

        [SetUp]
        public void SetUp()
        {
            _data = GameDataLoader.Load(StageOneBattleSim.Data());
        }

        private static RunState NewOfficialRunAtRest(string runId = "RUN-032B", long seed = 32001L, int floor = 1, int? stageIndexOverride = null, int? currentHp = null)
        {
            var meta = MetaSaveDTO.New();
            meta.UnlockedClasses.Add("ELE");
            meta.UnlockedClasses.Add("BEA");
            meta.UnlockedClasses.Add("HOL");
            var res = ClassSelectionFlow.TryStartNewRun(runId, seed, "NEC", RunStartProfile.FromMeta(meta));
            Assert.IsTrue(res.Started);
            var run = res.Run;
            run.Floor = floor;
            run.StageIndex = stageIndexOverride ?? 7; // F{floor}-N8 (보스 직전 공식 휴식 노드)
            if (currentHp.HasValue) run.CurrentHp = currentHp.Value;
            return run;
        }

        // =========================================================================
        // CHECK-01. 공식 휴식 노드 판정·세션 고정·버프 풀 3개 미만 오류·단일 기회
        // =========================================================================

        [Test]
        public void Check01_OfficialRestNodeValidation_SessionFixation_InsufficientBuffPoolError_AndSingleChoiceLimit()
        {
            var run = NewOfficialRunAtRest("RUN-CHK01", 32101L, floor: 1);

            // 1) 중간 휴식 칸 및 8번 보스 직전 휴식 칸만 허용, 전투/정예/보스/상점/이벤트 거부
            int midRestPos = run.Map.MidRestPosition(1);
            run.StageIndex = midRestPos - 1;
            Assert.IsTrue(OfficialRestFlow.IsOfficialRestNode(run, run.CurrentNodeId), "중간 휴식 칸은 공식 휴식 노드");

            run.StageIndex = 0; // F1-N1 (Battle)
            Assert.IsFalse(OfficialRestFlow.IsOfficialRestNode(run, "F1-N1"));
            Assert.IsFalse(OfficialRestFlow.TryEnterOrGetSession(run, run.RunId, "F1-N1", out _, out var nonRestSt));
            Assert.AreEqual(OfficialRestStatus.InvalidNodeKind, nonRestSt);

            run.Floor = 2;
            run.StageIndex = 5; // F2-N6 (Shop)
            Assert.IsFalse(OfficialRestFlow.TryEnterOrGetSession(run, run.RunId, "F2-N6", out _, out var shopSt));
            Assert.AreEqual(OfficialRestStatus.InvalidNodeKind, shopSt);

            // 2) RunId / NodeId 불일치, HP 0, 종료 런 거부
            run.Floor = 1;
            run.StageIndex = 7; // F1-N8 (Rest)
            Assert.IsFalse(OfficialRestFlow.TryEnterOrGetSession(run, "WRONG-RUN", "F1-N8", out _, out var runMis));
            Assert.AreEqual(OfficialRestStatus.RunIdMismatch, runMis);
            Assert.IsFalse(OfficialRestFlow.TryEnterOrGetSession(run, run.RunId, "F1-N7", out _, out var nodeMis));
            Assert.AreEqual(OfficialRestStatus.NodeIdMismatch, nodeMis);

            run.CurrentHp = 0;
            Assert.IsFalse(OfficialRestFlow.TryEnterOrGetSession(run, run.RunId, "F1-N8", out _, out var hp0St));
            Assert.AreEqual(OfficialRestStatus.RunNotInProgress, hp0St);
            run.CurrentHp = 50;

            // 3) 적격 버프 후보 3개 미만 -> 데이터 오류 (InsufficientBuffCandidates), 기회·완료·차감·RNG 0 (RD-11 PM-02)
            var twoBuffs = new[] { NodeBuffDefinition.OfficialAllyAtk, NodeBuffDefinition.OfficialFirstCrystal };
            Assert.IsFalse(OfficialRestFlow.TryEnterOrGetSession(run, run.RunId, "F1-N8", out var badSes, out var badPoolSt, twoBuffs));
            Assert.AreEqual(OfficialRestStatus.InsufficientBuffCandidates, badPoolSt);
            Assert.IsNull(badSes);
            Assert.IsFalse(run.ConsumedRestNodeIds.Contains("F1-N8"));
            Assert.IsFalse(run.HasConfirmedNodeEffect("F1-N8"));
            Assert.AreEqual(0L, run.EnsureRngStreams().ConsumedCountOf(RngStreamKey.ForNodeBuff(1, 7, 0)));

            // 4) 정상 진입 -> 서로 다른 공식 버프 3종 고정, 재진입 시 동일 세션 반환 및 RNG 소비 0
            Assert.IsTrue(OfficialRestFlow.TryEnterOrGetSession(run, run.RunId, "F1-N8", out var ses1, out var okSt));
            Assert.AreEqual(OfficialRestStatus.Ok, okSt);
            Assert.AreEqual(3, ses1.BuffCandidates.Count);
            Assert.AreEqual(3, ses1.BuffCandidates.Select(b => b.Id).Distinct(StringComparer.Ordinal).Count());
            Assert.IsTrue(OfficialRestFlow.TryEnterOrGetSession(run, run.RunId, "F1-N8", out var ses2, out _));
            Assert.AreSame(ses1, ses2);
            Assert.IsFalse(run.EnsureRngStreams().HasStream(RngStreamKey.ForNodeBuff(1, 7, 0)), "조회·재진입 시 NodeBuff RNG 미소비");

            // 5) 종료된 런 진입 거부
            RunFlow.Forfeit(run);
            Assert.IsFalse(OfficialRestFlow.TryEnterOrGetSession(run, run.RunId, "F1-N8", out _, out var endedSt));
            Assert.AreEqual(OfficialRestStatus.RunNotInProgress, endedSt);
        }

        // =========================================================================
        // CHECK-02. 회복 계약 (유효 최대 HP 30% 내림, 영구·임시 수정치, 최대 HP·요청 0 비활성)
        // =========================================================================

        [Test]
        public void Check02_RestHeal_Floor30PercentOfEffectiveMaxHp_IncludesPermAndTempModifiers_DisablesFullAndZeroRequest()
        {
            // 1) 공식 산식 검산 표 (RD-11 §5 PM-01): 65->19, 80->24, 95->28, 100->30, 1~3->0
            Assert.AreEqual(19, OfficialRestFlow.CalculateHealRequest(65));
            Assert.AreEqual(24, OfficialRestFlow.CalculateHealRequest(80));
            Assert.AreEqual(28, OfficialRestFlow.CalculateHealRequest(95));
            Assert.AreEqual(30, OfficialRestFlow.CalculateHealRequest(100));
            Assert.AreEqual(0, OfficialRestFlow.CalculateHealRequest(1));
            Assert.AreEqual(0, OfficialRestFlow.CalculateHealRequest(2));
            Assert.AreEqual(0, OfficialRestFlow.CalculateHealRequest(3));
            Assert.AreEqual(1, OfficialRestFlow.CalculateHealRequest(4));

            // 2) 70/80 -> 요청 24, 실제 10, 초과 14 (상한 80 보정)
            var run = NewOfficialRunAtRest("RUN-CHK02-A", 32201L, floor: 1, currentHp: 70);
            Assert.AreEqual(80, run.MaxHp);
            Assert.IsTrue(OfficialRestFlow.TryEnterOrGetSession(run, run.RunId, "F1-N8", out var ses, out _));

            // 취소 시 무변경·기회 미소비
            Assert.IsFalse(OfficialRestFlow.TryHeal(run, run.RunId, "F1-N8", ses.SessionId, out _, out var cancelSt, cancel: true));
            Assert.AreEqual(OfficialRestStatus.Cancelled, cancelSt);
            Assert.AreEqual(70, run.CurrentHp);
            Assert.IsFalse(run.ConsumedRestNodeIds.Contains("F1-N8"));

            Assert.IsTrue(OfficialRestFlow.TryHeal(run, run.RunId, "F1-N8", ses.SessionId, out var healRes, out var healOk));
            Assert.AreEqual(OfficialRestStatus.Ok, healOk);
            Assert.AreEqual((80, 70, 80, 24, 10, 14),
                (healRes.EffectiveMaxHp, healRes.HpBefore, healRes.HpAfter, healRes.Requested, healRes.Actual, healRes.Overheal));
            Assert.AreEqual(80, run.CurrentHp);
            Assert.IsTrue(run.ConsumedRestNodeIds.Contains("F1-N8"));
            Assert.IsTrue(run.HasConfirmedNodeEffect("F1-N8"));
            Assert.AreEqual("F1-N8", run.CurrentNodeId, "회복 효과① 확정만으로 자동 노드 완료② 하지 않는다");

            // 중복 회복 거부
            run.CurrentHp = 50;
            Assert.IsFalse(OfficialRestFlow.TryHeal(run, run.RunId, "F1-N8", ses.SessionId, out _, out var dupHeal));
            Assert.AreEqual(OfficialRestStatus.RestChoiceAlreadyConsumed, dupHeal);
            Assert.AreEqual(50, run.CurrentHp);

            // 3) 영구 + 임시 최대 HP 수정치 반영: 기본 80 + 영구 +10 + 임시 +5 = 유효 최대 HP 95 -> floor(95 * 0.30) = 28
            var runMod = NewOfficialRunAtRest("RUN-CHK02-MOD", 32202L, floor: 1, currentHp: 40);
            RunProgression.ApplyPermanentMaxHpDelta(runMod, 10); // 90
            Assert.IsTrue(RunProgression.TryAddTemporaryMaxHpModifier(runMod, "TEMP-HP-5", 5, out _)); // 95
            Assert.AreEqual(95, runMod.MaxHp);
            Assert.IsTrue(OfficialRestFlow.TryEnterOrGetSession(runMod, runMod.RunId, "F1-N8", out var sesMod, out _));
            Assert.IsTrue(OfficialRestFlow.TryHeal(runMod, runMod.RunId, "F1-N8", sesMod.SessionId, out var modHeal, out _));
            Assert.AreEqual(95, modHeal.EffectiveMaxHp);
            Assert.AreEqual(28, modHeal.Requested);
            Assert.AreEqual(28, modHeal.Actual);
            Assert.AreEqual(68, runMod.CurrentHp);

            // 4) 최대 HP 가득 참 상태 -> 회복 비활성화, 기회 미소비 (U11-6 A)
            var runFull = NewOfficialRunAtRest("RUN-CHK02-FULL", 32203L, floor: 1, currentHp: 80);
            var previewFull = OfficialRestFlow.PreviewHeal(runFull);
            Assert.IsFalse(previewFull.CanHeal);
            Assert.AreEqual(OfficialRestStatus.HealDisabledAtFullHp, previewFull.DisabledReason);
            Assert.IsTrue(OfficialRestFlow.TryEnterOrGetSession(runFull, runFull.RunId, "F1-N8", out var sesFull, out _));
            Assert.IsFalse(OfficialRestFlow.TryHeal(runFull, runFull.RunId, "F1-N8", sesFull.SessionId, out _, out var fullSt));
            Assert.AreEqual(OfficialRestStatus.HealDisabledAtFullHp, fullSt);
            Assert.IsFalse(runFull.ConsumedRestNodeIds.Contains("F1-N8"));
            Assert.IsFalse(sesFull.Consumed);

            // 5) 최대 HP 3 (요청량 0, 결손 HP 있음 1/3) -> 회복 비활성화, 최소 1 강제 없음, 기회 미소비 (U11-10 A)
            var runTiny = NewOfficialRunAtRest("RUN-CHK02-TINY", 32204L, floor: 1, currentHp: 1);
            RunProgression.ApplyPermanentMaxHpDelta(runTiny, -77); // 유효 최대 HP 3
            runTiny.CurrentHp = 1;
            Assert.AreEqual(3, runTiny.MaxHp);
            var previewTiny = OfficialRestFlow.PreviewHeal(runTiny);
            Assert.IsFalse(previewTiny.CanHeal);
            Assert.AreEqual(0, previewTiny.Requested);
            Assert.AreEqual(OfficialRestStatus.HealDisabledZeroRequest, previewTiny.DisabledReason);
            Assert.IsTrue(OfficialRestFlow.TryEnterOrGetSession(runTiny, runTiny.RunId, "F1-N8", out var sesTiny, out _));
            Assert.IsFalse(OfficialRestFlow.TryHeal(runTiny, runTiny.RunId, "F1-N8", sesTiny.SessionId, out _, out var zeroSt));
            Assert.AreEqual(OfficialRestStatus.HealDisabledZeroRequest, zeroSt);
            Assert.AreEqual(1, runTiny.CurrentHp);
            Assert.IsFalse(runTiny.ConsumedRestNodeIds.Contains("F1-N8"));
        }

        // =========================================================================
        // CHECK-03. 공식 버프 3종 선택·NodeBuff RNG·실패 원자성·획득 노드 미차감
        // =========================================================================

        [Test]
        public void Check03_RestBuffAcquisition_ThreeOfficialBuffs_NodeBuffRng_FailureAtomicity_AndExemptFromSameNodeDecrement()
        {
            var run = NewOfficialRunAtRest("RUN-CHK03", 32301L, floor: 1, currentHp: 80);
            // 앞 노드에서 기존 버프 1개 보유 상태 생성
            run.StageIndex = 6; // F1-N7
            Assert.IsTrue(RunPersistentEffects.TryAcquireNodeBuff(run, NodeBuffIds.AllyAtk, new BattleRandom(101), out var priorBuff, out _));
            int priorRemainingBefore = priorBuff.RemainingNodes;

            run.StageIndex = 7; // F1-N8 (Rest)
            var streams = run.EnsureRngStreams();
            var nbKey = RngStreamKey.ForNodeBuff(1, 7, 0);
            Assert.IsTrue(OfficialRestFlow.TryEnterOrGetSession(run, run.RunId, "F1-N8", out var ses, out _));
            Assert.IsFalse(streams.HasStream(nbKey));

            // 1) 후보 외 잘못된 버프 ID 및 취소 -> 기회·버프·RNG 스트림 생성 여부 전부 무변경
            Assert.IsFalse(OfficialRestFlow.TryAcquireBuff(run, run.RunId, "F1-N8", ses.SessionId, "NB.UNKNOWN", out _, out var badBuff));
            Assert.AreEqual(OfficialRestStatus.InvalidBuffChoice, badBuff);
            Assert.IsFalse(OfficialRestFlow.TryAcquireBuff(run, run.RunId, "F1-N8", ses.SessionId, NodeBuffIds.AllyAtk, out _, out var cancelBuff, cancel: true));
            Assert.AreEqual(OfficialRestStatus.Cancelled, cancelBuff);
            Assert.IsFalse(streams.HasStream(nbKey), "실패·취소 시 NodeBuff RNG 스트림 미생성");
            Assert.AreEqual(1, run.NodeBuffs.Count);
            Assert.IsFalse(run.ConsumedRestNodeIds.Contains("F1-N8"));

            // 2) 동일 정의(NB.ALLY_ATK) 선택 성공 -> 독립 중첩, 공식 NodeBuff RNG 1회 소비, 수명 1~3노드
            Assert.IsTrue(OfficialRestFlow.TryAcquireBuff(run, run.RunId, "F1-N8", ses.SessionId, NodeBuffIds.AllyAtk, out var buffRes, out var buffOk));
            Assert.AreEqual(OfficialRestStatus.Ok, buffOk);
            Assert.IsTrue(streams.HasStream(nbKey));
            Assert.AreEqual(1L, streams.ConsumedCountOf(nbKey));
            Assert.AreEqual(2, run.NodeBuffs.Count, "같은 정의의 서로 다른 버프 인스턴스는 독립 중첩");
            Assert.AreNotEqual(priorBuff.InstanceId, buffRes.AcquiredBuff.InstanceId);
            int newRemaining = buffRes.AcquiredBuff.RemainingNodes;
            Assert.IsTrue(newRemaining >= 1 && newRemaining <= 3);
            Assert.IsFalse(buffRes.AcquiredBuff.IsActiveAtNode("F1-N8"));
            Assert.IsTrue(buffRes.AcquiredBuff.IsActiveAtNode("F1-N9"));
            Assert.IsTrue(run.ConsumedRestNodeIds.Contains("F1-N8"));

            // 3) 동일 노드 중복 버프 선택 거부 -> RNG 추가 소비 0
            Assert.IsFalse(OfficialRestFlow.TryAcquireBuff(run, run.RunId, "F1-N8", ses.SessionId, NodeBuffIds.FirstCrystal, out _, out var dupBuff));
            Assert.AreEqual(OfficialRestStatus.RestChoiceAlreadyConsumed, dupBuff);
            Assert.AreEqual(1L, streams.ConsumedCountOf(nbKey));

            // 4) 휴식 노드 완료② -> 기존 버프만 1 차감, 신규 휴식 버프는 차감 제외
            Assert.IsTrue(RunProgression.TryCompleteNode(run, run.RunId, "F1-N8", out var comp));
            Assert.AreEqual(NodeCompleteStatus.Ok, comp.Status);
            Assert.AreEqual("F1-N9", run.CurrentNodeId);
            Assert.AreEqual(Math.Max(0, priorRemainingBefore - 1), priorBuff.RemainingNodes);
            Assert.AreEqual(newRemaining, buffRes.AcquiredBuff.RemainingNodes, "휴식 노드에서 신규 획득한 버프는 해당 노드 완료에서 차감 제외");

            // 5) 중복 원인 키 차단 시 RNG 스트림 미생성 원자성
            var runDupKey = NewOfficialRunAtRest("RUN-CHK03-DUP", 32302L, floor: 1, currentHp: 80);
            Assert.IsTrue(OfficialRestFlow.TryEnterOrGetSession(runDupKey, runDupKey.RunId, "F1-N8", out var sesDup, out _));
            string exactKey = $"OfficialRest:{runDupKey.RunId}:F1-N8:Buff:{NodeBuffIds.PlayerShield}";
            runDupKey.MarkRestCauseConfirmed(exactKey);
            Assert.IsFalse(OfficialRestFlow.TryAcquireBuff(runDupKey, runDupKey.RunId, "F1-N8", sesDup.SessionId, NodeBuffIds.PlayerShield, out _, out var dupKeySt));
            Assert.AreEqual(OfficialRestStatus.DuplicateCauseKey, dupKeySt);
            Assert.IsFalse(runDupKey.EnsureRngStreams().HasStream(RngStreamKey.ForNodeBuff(1, 7, 0)));
            Assert.IsFalse(runDupKey.ConsumedRestNodeIds.Contains("F1-N8"));
        }

        // =========================================================================
        // CHECK-04. 층 디버프 1개 정화·인스턴스/층/정화불가 구분·원인 키 보존·저주 제외
        // =========================================================================

        [Test]
        public void Check04_RestFloorDebuffPurify_RemovesSingleInstance_DistinguishesSameDefAndFloor_PreservesCauseKeysAndBlocksCurse()
        {
            var run = NewOfficialRunAtRest("RUN-CHK04", 32401L, floor: 2, currentHp: 60);
            Assert.IsTrue(OfficialRestFlow.TryEnterOrGetSession(run, run.RunId, "F2-N8", out var ses, out _));

            // 1) 정화 대상 없음 -> NoPurifiableTarget, 기회 미소비
            Assert.IsEmpty(OfficialRestFlow.PurifiableDebuffs(run));
            Assert.IsFalse(OfficialRestFlow.TryPurifyFloorDebuff(run, run.RunId, "F2-N8", ses.SessionId, 1, out _, out var emptySt));
            Assert.AreEqual(OfficialRestStatus.NoPurifiableTarget, emptySt);
            Assert.IsFalse(run.ConsumedRestNodeIds.Contains("F2-N8"));

            // 2) 저주 카드는 정화 불가 -> 기회·덱 무변경
            var curse = run.AddCard("CUR_001");
            Assert.IsFalse(OfficialRestFlow.TryPurifyCurseCard(run, curse, out var curseSt));
            Assert.AreEqual(OfficialRestStatus.CurseCardNotPurifiable, curseSt);
            Assert.IsTrue(run.Deck.Contains(curse));
            Assert.IsFalse(run.ConsumedRestNodeIds.Contains("F2-N8"));

            // 3) 현재 층 정화 가능 2개(동일 정의 서로 다른 인스턴스 포함) + 정화 불가 1개 + 다른 층 1개 구성
            Assert.IsTrue(RunPersistentEffects.TryAcquireFloorDebuffFromEvent(run, SchemaInvariants.CrusadePressureId, "EVT_P1", out var d1, out _, purifiable: true));
            // 같은 정의 ID의 두 번째 인스턴스(직접 추가하여 InstanceSequence·InstanceKey 구분 검증)
            var d2SameDef = new RunFloorDebuff(
                run.NextFloorDebuffSequence++,
                run.RunId,
                SchemaInvariants.CrusadePressureId,
                floor: 2,
                FloorDebuffSourceKind.Event,
                "EVT_P2",
                purifiable: true,
                FloorDebuffEffectKind.BattleStartPlayerVulnerable,
                value: 1);
            run.FloorDebuffs.Add(d2SameDef);
            Assert.IsTrue(RunPersistentEffects.TryAcquireFloorDebuffFromEvent(run, "FD.LOCKED", "EVT_LOCKED", out var dLocked, out _, purifiable: false));
            var dOtherFloor = new RunFloorDebuff(
                run.NextFloorDebuffSequence++,
                run.RunId,
                "FD.FLOOR1",
                floor: 1,
                FloorDebuffSourceKind.Event,
                "EVT_F1",
                purifiable: true,
                FloorDebuffEffectKind.BattleStartPlayerVulnerable,
                value: 1);
            run.FloorDebuffs.Add(dOtherFloor);

            Assert.AreEqual(2, OfficialRestFlow.PurifiableDebuffs(run).Count);
            int keysBefore = run.AppliedFloorDebuffSettlementKeys.Count;

            // 무효(없는 ID / 다른 층 / 정화 불가 / 불일치 InstanceKey / 취소) -> 모두 거부, 기회 미소비
            Assert.IsFalse(OfficialRestFlow.TryPurifyFloorDebuff(run, run.RunId, "F2-N8", ses.SessionId, 99999, out _, out var missingSt));
            Assert.AreEqual(OfficialRestStatus.InvalidPurifyTarget, missingSt);
            Assert.IsFalse(OfficialRestFlow.TryPurifyFloorDebuff(run, run.RunId, "F2-N8", ses.SessionId, dOtherFloor.InstanceSequence, out _, out var wrongFloorSt));
            Assert.AreEqual(OfficialRestStatus.WrongFloorDebuff, wrongFloorSt);
            Assert.IsFalse(OfficialRestFlow.TryPurifyFloorDebuff(run, run.RunId, "F2-N8", ses.SessionId, dLocked.InstanceSequence, out _, out var lockedSt));
            Assert.AreEqual(OfficialRestStatus.DebuffNotPurifiable, lockedSt);
            Assert.IsFalse(OfficialRestFlow.TryPurifyFloorDebuff(run, run.RunId, "F2-N8", ses.SessionId, d1.InstanceSequence, out _, out var staleKeySt, expectedInstanceKey: "WRONG/KEY"));
            Assert.AreEqual(OfficialRestStatus.InvalidPurifyTarget, staleKeySt);
            Assert.IsFalse(OfficialRestFlow.TryPurifyFloorDebuff(run, run.RunId, "F2-N8", ses.SessionId, d1.InstanceSequence, out _, out var cancelSt, cancel: true));
            Assert.AreEqual(OfficialRestStatus.Cancelled, cancelSt);
            Assert.IsFalse(run.ConsumedRestNodeIds.Contains("F2-N8"));

            // 4) d1만 정화 성공 -> d1만 제거, d2SameDef·dLocked·dOtherFloor 유지, 원인 키 보존, 기회 소비
            Assert.IsTrue(OfficialRestFlow.TryPurifyFloorDebuff(run, run.RunId, "F2-N8", ses.SessionId, d1.InstanceSequence, out var purRes, out var purOk, expectedInstanceKey: d1.InstanceKey));
            Assert.AreEqual(OfficialRestStatus.Ok, purOk);
            Assert.AreEqual(d1.InstanceSequence, purRes.PurifiedInstanceSequence);
            Assert.AreEqual(d1.InstanceKey, purRes.PurifiedInstanceKey);
            Assert.IsFalse(run.FloorDebuffs.Contains(d1));
            Assert.IsTrue(run.FloorDebuffs.Contains(d2SameDef), "같은 정의 ID의 다른 인스턴스는 유지된다");
            Assert.IsTrue(run.FloorDebuffs.Contains(dLocked));
            Assert.IsTrue(run.FloorDebuffs.Contains(dOtherFloor));
            Assert.IsTrue(run.ConsumedRestNodeIds.Contains("F2-N8"));
            Assert.AreEqual(keysBefore, run.AppliedFloorDebuffSettlementKeys.Count, "정화된 디버프의 원인 키를 임의 제거하지 않는다");
            Assert.IsTrue(run.AppliedFloorDebuffSettlementKeys.Contains("Cause:EVT_P1"));

            // 5) 정화 후 d2 추가 정화 및 회복·버프 교차 선택 거부
            Assert.IsFalse(OfficialRestFlow.TryPurifyFloorDebuff(run, run.RunId, "F2-N8", ses.SessionId, d2SameDef.InstanceSequence, out _, out var dupPur));
            Assert.AreEqual(OfficialRestStatus.RestChoiceAlreadyConsumed, dupPur);
            Assert.IsFalse(OfficialRestFlow.TryHeal(run, run.RunId, "F2-N8", ses.SessionId, out _, out var postHeal));
            Assert.AreEqual(OfficialRestStatus.RestChoiceAlreadyConsumed, postHeal);
            Assert.IsFalse(OfficialRestFlow.TryAcquireBuff(run, run.RunId, "F2-N8", ses.SessionId, NodeBuffIds.AllyAtk, out _, out var postBuff));
            Assert.AreEqual(OfficialRestStatus.RestChoiceAlreadyConsumed, postBuff);
        }

        // =========================================================================
        // CHECK-05. 교차 선택 차단·공식↔레거시 우회 차단·①/② 분리
        // =========================================================================

        [Test]
        public void Check05_CrossChoiceAtomicity_BlocksHealBuffPurifyCrossAndLegacyRestFlowBypass_WithStep1Step2Separation()
        {
            // 1) 공식 휴식 세션 진입 직후: 레거시 RestFlow.Heal 및 RestFlow.Upgrade(카드 강화) 우회 차단
            var run1 = NewOfficialRunAtRest("RUN-CHK05-A", 32501L, floor: 1, currentHp: 50);
            Assert.IsTrue(RunPersistentEffects.TryAcquireFloorDebuffFromEvent(run1, SchemaInvariants.CrusadePressureId, "CHK05_D1", out var d1, out _));
            Assert.IsTrue(OfficialRestFlow.TryEnterOrGetSession(run1, run1.RunId, "F1-N8", out var ses1, out _));
            var upgradable = run1.Deck.First(c => RunDeckRules.IsUpgradable(c, _data.Cards));

            Assert.IsFalse(RestFlow.Upgrade(run1, _data, upgradable.InstanceId), "공식 휴식 세션이 열린 노드에서 레거시 카드 강화 우회 금지");
            Assert.IsFalse(upgradable.Upgraded);
            Assert.IsFalse(RestFlow.Heal(run1, _data), "공식 휴식 세션이 열린 노드에서 레거시 회복 우회 금지");
            Assert.AreEqual(50, run1.CurrentHp);

            // 효과 확정① 전에는 노드 완료② 거부
            Assert.IsFalse(RunProgression.TryCompleteNode(run1, run1.RunId, "F1-N8", out var beforeConfirm));
            Assert.AreEqual(NodeCompleteStatus.EffectNotConfirmed, beforeConfirm.Status);

            // 회복 확정① 후 버프·정화·레거시 모두 거부
            Assert.IsTrue(OfficialRestFlow.TryHeal(run1, run1.RunId, "F1-N8", ses1.SessionId, out _, out _));
            Assert.IsFalse(OfficialRestFlow.TryAcquireBuff(run1, run1.RunId, "F1-N8", ses1.SessionId, NodeBuffIds.AllyAtk, out _, out _));
            Assert.IsFalse(OfficialRestFlow.TryPurifyFloorDebuff(run1, run1.RunId, "F1-N8", ses1.SessionId, d1.InstanceSequence, out _, out _));
            Assert.IsFalse(RunPersistentEffects.TryPurifyFloorDebuff(run1, d1.InstanceSequence, out _));
            Assert.IsFalse(RestFlow.Upgrade(run1, _data, upgradable.InstanceId));

            // 완료② 실행 후 완료된 휴식 노드 재진입 거부
            Assert.IsTrue(RunProgression.TryCompleteNode(run1, run1.RunId, "F1-N8", out var done1));
            Assert.AreEqual(NodeCompleteStatus.Ok, done1.Status);
            Assert.AreEqual("F1-N9", run1.CurrentNodeId);
            Assert.IsFalse(OfficialRestFlow.TryEnterOrGetSession(run1, run1.RunId, "F1-N8", out _, out var doneSt));
            Assert.AreEqual(OfficialRestStatus.NodeAlreadyCompleted, doneSt);

            // 이전 휴식 노드의 SessionId를 다른 휴식 노드(F2-N8)에 재사용 거부
            run1.Floor = 2;
            run1.StageIndex = 7; // F2-N8 (Rest)
            run1.CurrentHp = 40;
            Assert.IsTrue(OfficialRestFlow.TryEnterOrGetSession(run1, run1.RunId, "F2-N8", out var sesF2, out _));
            Assert.IsFalse(OfficialRestFlow.TryHeal(run1, run1.RunId, "F2-N8", ses1.SessionId, out _, out var staleSesSt));
            Assert.AreEqual(OfficialRestStatus.SessionMismatch, staleSesSt);
            Assert.AreEqual(40, run1.CurrentHp);
            Assert.IsFalse(sesF2.Consumed);

            // 2) 레거시 RestFlow로 이미 소비한 노드에서 공식 휴식 진입 차단
            var run2 = NewOfficialRunAtRest("RUN-CHK05-B", 32502L, floor: 1, currentHp: 50);
            Assert.IsTrue(RestFlow.Heal(run2, _data));
            Assert.IsFalse(OfficialRestFlow.TryEnterOrGetSession(run2, run2.RunId, "F1-N8", out _, out var alreadySt));
            Assert.AreEqual(OfficialRestStatus.RestChoiceAlreadyConsumed, alreadySt);

            // 3) 공식 5층 맵 런의 비휴식 노드에서 RunPersistentEffects.TryPurifyFloorDebuff 직접 우회 차단
            var run3 = NewOfficialRunAtRest("RUN-CHK05-C", 32503L, floor: 1, stageIndexOverride: 0, currentHp: 50); // F1-N1 (Battle)
            Assert.IsTrue(RunPersistentEffects.TryAcquireFloorDebuffFromEvent(run3, SchemaInvariants.CrusadePressureId, "CHK05_D3", out var d3, out _));
            Assert.IsFalse(RunPersistentEffects.TryPurifyFloorDebuff(run3, d3.InstanceSequence, out var nonRestPurify));
            Assert.AreEqual(RestPurifyResult.InvalidTarget, nonRestPurify);
            Assert.IsTrue(run3.FloorDebuffs.Contains(d3));
        }

        [Test]
        public void Check05_LegacyTwoFloorRestFlowCompatibility_PreservedWithoutRegression()
        {
            var legacy = RunFlow.NewRun("RUN-LEG-REST", 32504L, "NEC", 80, StageOneBattleSim.NecStartDeck, Array.Empty<string>(), mode: RunMode.TwoFloors);
            legacy.StageIndex = 7;
            legacy.CurrentHp = 40;
            Assert.IsTrue(RestFlow.Heal(legacy, _data));
            Assert.AreEqual(64, legacy.CurrentHp);

            var up = legacy.Deck.First(c => RunDeckRules.IsUpgradable(c, _data.Cards));
            Assert.IsTrue(RestFlow.Upgrade(legacy, _data, up.InstanceId));
            Assert.IsTrue(up.Upgraded);
        }

        // =========================================================================
        // CHECK-06. 보스 직전 휴식 -> 보스 -> 층 이동 수명·정리 회귀 보존
        // =========================================================================

        [Test]
        public void Check06_FloorTransitionAfterBossRest_PreservesClearedBuffsDebuffsAndFullHealOrder()
        {
            var run = NewOfficialRunAtRest("RUN-CHK06", 32601L, floor: 1, currentHp: 50);
            Assert.IsTrue(RunPersistentEffects.TryAcquireFloorDebuffFromEvent(run, SchemaInvariants.CrusadePressureId, "CHK06_D", out _, out _));

            // F1-N8 휴식에서 버프 획득 -> F1-N9 보스 진입 시 활성 확인
            Assert.IsTrue(OfficialRestFlow.TryEnterOrGetSession(run, run.RunId, "F1-N8", out var ses, out _));
            Assert.IsTrue(OfficialRestFlow.TryAcquireBuff(run, run.RunId, "F1-N8", ses.SessionId, NodeBuffIds.PlayerShield, out var bRes, out _));
            Assert.IsTrue(RunProgression.TryCompleteNode(run, run.RunId, "F1-N8", out _));
            Assert.AreEqual("F1-N9", run.CurrentNodeId);
            Assert.IsTrue(bRes.AcquiredBuff.IsActiveAtNode("F1-N9"));

            // F1-N9 보스 완료 -> F2-N1 층 이동: 기존 층 버프·디버프 전부 제거 + 완전 회복 (RD-11 F01)
            Assert.IsTrue(RunProgression.TryConfirmNodeEffect(run, run.RunId, "F1-N9", "BossClear", out _, out _));
            Assert.IsTrue(RunProgression.TryCompleteNode(run, run.RunId, "F1-N9", out var trans));
            Assert.AreEqual(NodeCompleteStatus.Ok, trans.Status);
            Assert.IsTrue(trans.FloorTransitioned);
            Assert.AreEqual("F2-N1", run.CurrentNodeId);
            Assert.AreEqual(run.MaxHp, run.CurrentHp);
            Assert.IsEmpty(run.NodeBuffs);
            Assert.IsEmpty(run.FloorDebuffs);
        }
    }
}
