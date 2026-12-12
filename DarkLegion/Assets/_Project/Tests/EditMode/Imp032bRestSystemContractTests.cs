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

            // 2) 공식 5층 맵 런에서는 세션 생성 전 레거시 RestFlow.Heal도 차단되며, 직접 정화로 소비한 노드에서는 공식 휴식 진입 차단
            var run2 = NewOfficialRunAtRest("RUN-CHK05-B", 32502L, floor: 1, currentHp: 50);
            Assert.IsFalse(RestFlow.Heal(run2, _data), "공식 5층 맵 런에서 세션 생성 전 레거시 회복 차단");
            Assert.IsTrue(RunPersistentEffects.TryAcquireFloorDebuffFromEvent(run2, SchemaInvariants.CrusadePressureId, "CHK05_D2", out var d2, out _));
            Assert.IsTrue(RunPersistentEffects.TryPurifyFloorDebuff(run2, d2.InstanceSequence, out _));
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

        // =========================================================================
        // PM-CHECK-01 ~ PM-CHECK-03. 추가 집중 검증 회귀 테스트
        // =========================================================================

        [Test]
        public void PmCheck01_OfficialMapBlocksLegacyRestUpgradeAndHealBeforeAndAfterSession_WhilePreservingLegacyTwoFloorCompatibility()
        {
            // 1) 공식 5층 맵 런 휴식 노드(F1-N8): 공식 세션 생성 전 레거시 RestFlow.Upgrade 및 RestFlow.Heal 직접 우회 차단
            var run = NewOfficialRunAtRest("RUN-PMC01-A", 32701L, floor: 1, currentHp: 50);
            var upCard = run.Deck.First(c => RunDeckRules.IsUpgradable(c, _data.Cards));

            Assert.IsFalse(RestFlow.Upgrade(run, _data, upCard.InstanceId), "공식 5층 맵 런에서 세션 생성 전 레거시 카드 강화 금지 (RD-11 §5, RP-06 F57)");
            Assert.IsFalse(upCard.Upgraded);
            Assert.IsFalse(run.ConsumedRestNodeIds.Contains("F1-N8"));
            Assert.IsFalse(run.HasConfirmedNodeEffect("F1-N8"));

            Assert.IsFalse(RestFlow.Heal(run, _data), "공식 5층 맵 런에서 세션 생성 전 레거시 회복 우회 금지 (RD-11 §5·§9 #8)");
            Assert.AreEqual(50, run.CurrentHp);
            Assert.IsFalse(run.ConsumedRestNodeIds.Contains("F1-N8"));
            Assert.IsFalse(run.HasConfirmedNodeEffect("F1-N8"));

            // 중간 휴식 노드에서도 동일하게 세션 생성 전 레거시 우회 차단
            int midRestPos = run.Map.MidRestPosition(1);
            run.StageIndex = midRestPos - 1;
            Assert.IsTrue(OfficialRestFlow.IsOfficialRestNode(run, run.CurrentNodeId));
            Assert.IsFalse(RestFlow.Upgrade(run, _data, upCard.InstanceId));
            Assert.IsFalse(RestFlow.Heal(run, _data));
            Assert.IsFalse(upCard.Upgraded);
            Assert.AreEqual(50, run.CurrentHp);

            // 2) 공식 휴식 선택 후 레거시 경로 재실행 차단
            run.StageIndex = 7; // F1-N8
            Assert.IsTrue(OfficialRestFlow.TryEnterOrGetSession(run, run.RunId, "F1-N8", out var ses, out _));
            Assert.IsTrue(OfficialRestFlow.TryHeal(run, run.RunId, "F1-N8", ses.SessionId, out _, out _));
            run.CurrentHp = 40;
            Assert.IsFalse(RestFlow.Heal(run, _data));
            Assert.IsFalse(RestFlow.Upgrade(run, _data, upCard.InstanceId));
            Assert.AreEqual(40, run.CurrentHp);
            Assert.IsFalse(upCard.Upgraded);

            // 3) 비휴식 노드·완료 노드·종료 런·HP 0 상태 우회 차단
            var edgeRun = NewOfficialRunAtRest("RUN-PMC01-EDGE", 32702L, floor: 1, stageIndexOverride: 0, currentHp: 50); // F1-N1 (Battle)
            var edgeCard = edgeRun.Deck.First(c => RunDeckRules.IsUpgradable(c, _data.Cards));
            Assert.IsFalse(RestFlow.Heal(edgeRun, _data));
            Assert.IsFalse(RestFlow.Upgrade(edgeRun, _data, edgeCard.InstanceId));

            edgeRun.StageIndex = 7; // F1-N8
            edgeRun.CurrentHp = 0;
            Assert.IsFalse(RestFlow.Heal(edgeRun, _data));
            Assert.IsFalse(RestFlow.Upgrade(edgeRun, _data, edgeCard.InstanceId));
            Assert.IsFalse(OfficialRestFlow.TryEnterOrGetSession(edgeRun, edgeRun.RunId, "F1-N8", out _, out var hp0St));
            Assert.AreEqual(OfficialRestStatus.RunNotInProgress, hp0St);

            edgeRun.CurrentHp = 50;
            RunFlow.Forfeit(edgeRun);
            Assert.IsFalse(RestFlow.Heal(edgeRun, _data));
            Assert.IsFalse(RestFlow.Upgrade(edgeRun, _data, edgeCard.InstanceId));

            // 4) 레거시 2층 런(run.Map == null) 호환성 유지
            var legacy = RunFlow.NewRun("RUN-PMC01-LEG", 32703L, "NEC", 80, StageOneBattleSim.NecStartDeck, Array.Empty<string>(), mode: RunMode.TwoFloors);
            legacy.StageIndex = 7;
            legacy.CurrentHp = 40;
            var legOpt = RestFlow.Options(legacy, _data);
            Assert.IsTrue(legOpt.CanHeal);
            Assert.IsTrue(legOpt.CanUpgrade);
            Assert.IsTrue(RestFlow.Heal(legacy, _data));
            Assert.AreEqual(64, legacy.CurrentHp);
            var legUp = legacy.Deck.First(c => RunDeckRules.IsUpgradable(c, _data.Cards));
            Assert.IsTrue(RestFlow.Upgrade(legacy, _data, legUp.InstanceId));
            Assert.IsTrue(legUp.Upgraded);
        }

        [Test]
        public void PmCheck02_DirectPurifyAndOfficialRestSessionConsistency_BeforeAfterSessionAndFailureAtomicity()
        {
            // 1) 공식 세션 생성 전 직접 정화 성공 -> 기회·원인 키·효과① 기록 일치, 이후 공식 세션 진입 차단, 정산 키 보존
            var runBefore = NewOfficialRunAtRest("RUN-PMC02-PRE", 32711L, floor: 1, currentHp: 50);
            Assert.IsTrue(RunPersistentEffects.TryAcquireFloorDebuffFromEvent(runBefore, SchemaInvariants.CrusadePressureId, "PMC02_PRE", out var dPre, out _));
            int keysBefore = runBefore.AppliedFloorDebuffSettlementKeys.Count;

            Assert.IsTrue(RunPersistentEffects.CanPurifyAtRest(runBefore));
            Assert.IsTrue(RunPersistentEffects.TryPurifyFloorDebuff(runBefore, dPre.InstanceSequence, out var preRes));
            Assert.AreEqual(RestPurifyResult.Ok, preRes);
            string expectedPreKey = $"OfficialRest:{runBefore.RunId}:F1-N8:Purify:{dPre.InstanceKey}";
            Assert.IsTrue(runBefore.ConsumedRestNodeIds.Contains("F1-N8"));
            Assert.IsTrue(runBefore.HasConfirmedRestCauseKey(expectedPreKey), "직접 정화도 공식 원인 키를 기록해야 한다");
            Assert.IsTrue(runBefore.TryGetConfirmedNodeEffect("F1-N8", out var preConf));
            Assert.AreEqual(expectedPreKey, preConf.EffectId);
            Assert.AreEqual(keysBefore, runBefore.AppliedFloorDebuffSettlementKeys.Count);
            Assert.IsTrue(runBefore.AppliedFloorDebuffSettlementKeys.Contains("Cause:PMC02_PRE"));
            Assert.IsFalse(RunPersistentEffects.CanPurifyAtRest(runBefore));

            Assert.IsFalse(OfficialRestFlow.TryEnterOrGetSession(runBefore, runBefore.RunId, "F1-N8", out _, out var postPreSt));
            Assert.AreEqual(OfficialRestStatus.RestChoiceAlreadyConsumed, postPreSt);
            Assert.IsTrue(RunProgression.TryCompleteNode(runBefore, runBefore.RunId, "F1-N8", out var compPre));
            Assert.AreEqual(NodeCompleteStatus.Ok, compPre.Status);

            // 2) 공식 세션 생성 후 직접 정화 성공 -> 공식 세션 Consumed/Choice/EffectKey 동기화 및 이후 공식 선택 전부 차단
            var runAfter = NewOfficialRunAtRest("RUN-PMC02-POST", 32712L, floor: 1, currentHp: 50);
            Assert.IsTrue(RunPersistentEffects.TryAcquireFloorDebuffFromEvent(runAfter, SchemaInvariants.CrusadePressureId, "PMC02_POST1", out var dPost1, out _));
            Assert.IsTrue(RunPersistentEffects.TryAcquireFloorDebuffFromEvent(runAfter, "FD.SECOND", "PMC02_POST2", out var dPost2, out _, FloorDebuffEffectKind.Custom, 1, purifiable: true));
            Assert.IsTrue(OfficialRestFlow.TryEnterOrGetSession(runAfter, runAfter.RunId, "F1-N8", out var sesAfter, out _));

            Assert.IsTrue(RunPersistentEffects.TryPurifyFloorDebuff(runAfter, dPost1.InstanceSequence, out var postRes));
            Assert.AreEqual(RestPurifyResult.Ok, postRes);
            string expectedPostKey = $"OfficialRest:{runAfter.RunId}:F1-N8:Purify:{dPost1.InstanceKey}";
            Assert.IsTrue(sesAfter.Consumed, "공식 세션 생성 후 직접 정화 시 세션 Consumed 상태도 동기화되어야 한다");
            Assert.AreEqual(OfficialRestChoiceKind.PurifyDebuff, sesAfter.ConsumedChoice);
            Assert.AreEqual(expectedPostKey, sesAfter.ConsumedEffectKey);
            Assert.IsTrue(runAfter.HasConfirmedRestCauseKey(expectedPostKey));
            Assert.IsTrue(runAfter.TryGetConfirmedNodeEffect("F1-N8", out var postConf));
            Assert.AreEqual(expectedPostKey, postConf.EffectId);
            Assert.IsFalse(runAfter.FloorDebuffs.Contains(dPost1));
            Assert.IsTrue(runAfter.FloorDebuffs.Contains(dPost2));

            // 직접 정화 이후 공식 회복·버프·정화 재실행 및 이미 제거된 대상 재시도 전부 차단
            Assert.IsFalse(OfficialRestFlow.TryHeal(runAfter, runAfter.RunId, "F1-N8", sesAfter.SessionId, out _, out var postHealSt));
            Assert.AreEqual(OfficialRestStatus.RestChoiceAlreadyConsumed, postHealSt);
            Assert.IsFalse(OfficialRestFlow.TryAcquireBuff(runAfter, runAfter.RunId, "F1-N8", sesAfter.SessionId, NodeBuffIds.AllyAtk, out _, out var postBuffSt));
            Assert.AreEqual(OfficialRestStatus.RestChoiceAlreadyConsumed, postBuffSt);
            Assert.IsFalse(OfficialRestFlow.TryPurifyFloorDebuff(runAfter, runAfter.RunId, "F1-N8", sesAfter.SessionId, dPost2.InstanceSequence, out _, out var postPurSt));
            Assert.AreEqual(OfficialRestStatus.RestChoiceAlreadyConsumed, postPurSt);
            Assert.IsFalse(RunPersistentEffects.TryPurifyFloorDebuff(runAfter, dPost1.InstanceSequence, out var alreadyRemovedSt));
            Assert.AreEqual(RestPurifyResult.RestChoiceAlreadyConsumed, alreadyRemovedSt);

            // 3) 회복 또는 버프 선택 후 직접 정화 거부
            var runBuff = NewOfficialRunAtRest("RUN-PMC02-BUFF", 32713L, floor: 1, currentHp: 50);
            Assert.IsTrue(RunPersistentEffects.TryAcquireFloorDebuffFromEvent(runBuff, SchemaInvariants.CrusadePressureId, "PMC02_B", out var dBuff, out _));
            Assert.IsTrue(OfficialRestFlow.TryEnterOrGetSession(runBuff, runBuff.RunId, "F1-N8", out var sesBuff, out _));
            Assert.IsTrue(OfficialRestFlow.TryAcquireBuff(runBuff, runBuff.RunId, "F1-N8", sesBuff.SessionId, NodeBuffIds.FirstCrystal, out _, out _));
            Assert.IsFalse(RunPersistentEffects.CanPurifyAtRest(runBuff));
            Assert.IsFalse(RunPersistentEffects.TryPurifyFloorDebuff(runBuff, dBuff.InstanceSequence, out var afterBuffPur));
            Assert.AreEqual(RestPurifyResult.RestChoiceAlreadyConsumed, afterBuffPur);
            Assert.IsTrue(runBuff.FloorDebuffs.Contains(dBuff));

            // 4) 공식 API 정상 경로: EffectConfirmation의 EffectId와 공식 effectKey 일치 + 정산 키 보존
            var runOff = NewOfficialRunAtRest("RUN-PMC02-OFF", 32714L, floor: 1, currentHp: 50);
            Assert.IsTrue(RunPersistentEffects.TryAcquireFloorDebuffFromEvent(runOff, SchemaInvariants.CrusadePressureId, "PMC02_OFF", out var dOff, out _));
            Assert.IsTrue(OfficialRestFlow.TryEnterOrGetSession(runOff, runOff.RunId, "F1-N8", out var sesOff, out _));
            Assert.IsTrue(OfficialRestFlow.TryPurifyFloorDebuff(runOff, runOff.RunId, "F1-N8", sesOff.SessionId, dOff.InstanceSequence, out var offRes, out var offSt, expectedInstanceKey: dOff.InstanceKey));
            Assert.AreEqual(OfficialRestStatus.Ok, offSt);
            Assert.IsTrue(runOff.TryGetConfirmedNodeEffect("F1-N8", out var offConf));
            Assert.AreEqual(offRes.EffectKey, offConf.EffectId);
            Assert.IsTrue(runOff.HasConfirmedRestCauseKey(offRes.EffectKey));
            Assert.IsTrue(sesOff.Consumed);
            Assert.AreEqual(offRes.EffectKey, sesOff.ConsumedEffectKey);
            Assert.IsTrue(runOff.AppliedFloorDebuffSettlementKeys.Contains("Cause:PMC02_OFF"));
        }

        [Test]
        public void PmCheck03_FailureAtomicityAndQueryConsistency_HealEffectiveMaxHpBuffRngAndRestFlowOptions()
        {
            // 1) 회복: 만료된 바운드 임시 최대 HP 수정치가 있는 상태에서 읽기 전용 유효 최대 HP 계산과 실제 재계산 일치 + 실패 시 전 상태 무변경
            var runExp = NewOfficialRunAtRest("RUN-PMC03-HEAL", 32721L, floor: 1, currentHp: 75);
            Assert.IsTrue(RunPersistentEffects.TryAcquireNodeBuff(runExp, NodeBuffIds.AllyAtk, new BattleRandom(55), out var tempBuff, out _));
            Assert.IsTrue(RunProgression.TryAddTemporaryMaxHpModifier(runExp, "MOD-TEMP-10", 10, out _, boundNodeBuffInstanceId: tempBuff.InstanceId));
            Assert.AreEqual(90, runExp.MaxHp);
            runExp.CurrentHp = 85; // 버프 만료 후 유효 최대 HP는 80이므로 이미 최대 HP 도달 상태
            runExp.NodeBuffs.Remove(tempBuff); // 아직 RecalculateEffectiveMaxHp 호출 전 (runExp.MaxHp == 90, CurrentHp == 85)

            var previewExp = OfficialRestFlow.PreviewHeal(runExp);
            Assert.AreEqual(80, previewExp.EffectiveMaxHp);
            Assert.IsFalse(previewExp.CanHeal);
            Assert.AreEqual(OfficialRestStatus.HealDisabledAtFullHp, previewExp.DisabledReason);
            Assert.AreEqual(90, runExp.MaxHp, "PreviewHeal은 상태를 변경하지 않는다");
            Assert.AreEqual(85, runExp.CurrentHp);
            Assert.AreEqual(1, runExp.TemporaryMaxHpModifiers.Count);

            Assert.IsTrue(OfficialRestFlow.TryEnterOrGetSession(runExp, runExp.RunId, "F1-N8", out var sesExp, out _));
            Assert.IsFalse(OfficialRestFlow.TryHeal(runExp, runExp.RunId, "F1-N8", sesExp.SessionId, out _, out var expHealSt));
            Assert.AreEqual(OfficialRestStatus.HealDisabledAtFullHp, expHealSt);
            Assert.AreEqual(90, runExp.MaxHp, "회복 실패 시 MaxHp 무변경");
            Assert.AreEqual(85, runExp.CurrentHp, "회복 실패 시 CurrentHp 무변경");
            Assert.AreEqual(1, runExp.TemporaryMaxHpModifiers.Count, "회복 실패 시 임시 최대 HP 수정치 목록 무변경");
            Assert.IsFalse(runExp.ConsumedRestNodeIds.Contains("F1-N8"));
            Assert.AreEqual(0, runExp.ConfirmedRestCauseKeys.Count);
            Assert.IsFalse(runExp.HasConfirmedNodeEffect("F1-N8"));

            // 실제 재계산 결과가 PreviewHeal의 EffectiveMaxHp(80)와 정확히 일치
            var recalc = RunProgression.RecalculateEffectiveMaxHp(runExp);
            Assert.AreEqual(previewExp.EffectiveMaxHp, recalc.MaxHpAfter);

            // 2) 버프: 기존 NodeBuff RNG 스트림이 이미 존재하는 상태에서 실패·취소 시 기존 스트림 상태 정확 보존
            var runRng = NewOfficialRunAtRest("RUN-PMC03-RNG", 32722L, floor: 1, currentHp: 80);
            var streams = runRng.EnsureRngStreams();
            var buffKey = RngStreamKey.ForNodeBuff(1, 7, 0);
            var preRng = streams.Get(buffKey);
            _ = preRng.Next(0, 100);
            Assert.IsTrue(streams.TryCaptureState(buffKey, out var stateBefore));
            long consumedBefore = streams.ConsumedCountOf(buffKey);

            Assert.IsTrue(OfficialRestFlow.TryEnterOrGetSession(runRng, runRng.RunId, "F1-N8", out var sesRng, out _));
            Assert.IsFalse(OfficialRestFlow.TryAcquireBuff(runRng, runRng.RunId, "F1-N8", sesRng.SessionId, "NB.INVALID", out _, out _));
            Assert.IsFalse(OfficialRestFlow.TryAcquireBuff(runRng, runRng.RunId, "F1-N8", sesRng.SessionId, NodeBuffIds.AllyAtk, out _, out _, cancel: true));
            Assert.IsTrue(streams.TryCaptureState(buffKey, out var stateAfter));
            Assert.AreEqual(stateBefore.Seed, stateAfter.Seed);
            Assert.AreEqual(stateBefore.ConsumedCount, stateAfter.ConsumedCount);
            Assert.AreEqual(consumedBefore, streams.ConsumedCountOf(buffKey));
            Assert.AreEqual(0, runRng.NodeBuffs.Count);
            Assert.AreEqual(0, runRng.EffectEvents.Count);

            // 3) 조회 일관성: RestFlow.Options 및 CanPurifyAtRest가 실제 실행 가능 여부와 100% 일치 (상태·RNG 무변경)
            var runQ = NewOfficialRunAtRest("RUN-PMC03-QUERY", 32723L, floor: 1, currentHp: 50);
            Assert.IsTrue(RunPersistentEffects.TryAcquireFloorDebuffFromEvent(runQ, SchemaInvariants.CrusadePressureId, "PMC03_D", out var dQ, out _));

            // 비휴식 노드(F1-N1): CanHeal=false, CanUpgrade=false, CanPurify=false
            runQ.StageIndex = 0; // F1-N1
            var optNonRest = RestFlow.Options(runQ, _data);
            Assert.IsFalse(optNonRest.CanHeal, "비휴식 노드에서 CanHeal=false");
            Assert.IsFalse(optNonRest.CanUpgrade, "비휴식 노드에서 CanUpgrade=false");
            Assert.IsFalse(optNonRest.CanPurify, "비휴식 노드에서 CanPurify=false");
            Assert.IsFalse(RunPersistentEffects.CanPurifyAtRest(runQ), "비휴식 노드에서 CanPurifyAtRest=false");

            // 공식 5층 휴식 노드(F1-N8) 세션 생성 전: 레거시 CanHeal/CanUpgrade=false, CanPurify=true
            runQ.StageIndex = 7; // F1-N8
            var optPreSes = RestFlow.Options(runQ, _data);
            Assert.IsFalse(optPreSes.CanHeal, "공식 5층 맵 런에서 레거시 RestFlow.Options.CanHeal=false");
            Assert.IsFalse(optPreSes.CanUpgrade, "공식 5층 맵 런에서 레거시 RestFlow.Options.CanUpgrade=false");
            Assert.IsTrue(optPreSes.CanPurify, "정화 대상이 있는 공식 휴식 노드에서는 CanPurify=true");

            // HP 0 상태: CanPurifyAtRest=false, RestFlow.Options 전부 false
            runQ.CurrentHp = 0;
            Assert.IsFalse(RunPersistentEffects.CanPurifyAtRest(runQ), "HP 0에서는 CanPurifyAtRest=false");
            var optHp0 = RestFlow.Options(runQ, _data);
            Assert.IsFalse(optHp0.CanHeal);
            Assert.IsFalse(optHp0.CanUpgrade);
            Assert.IsFalse(optHp0.CanPurify);
            runQ.CurrentHp = 50;

            // 공식 세션 진입 + 회복 소비 후: Options 전부 false, CanPurifyAtRest=false
            Assert.IsTrue(OfficialRestFlow.TryEnterOrGetSession(runQ, runQ.RunId, "F1-N8", out var sesQ, out _));
            Assert.IsTrue(OfficialRestFlow.TryHeal(runQ, runQ.RunId, "F1-N8", sesQ.SessionId, out _, out _));
            var optConsumed = RestFlow.Options(runQ, _data);
            Assert.IsFalse(optConsumed.CanHeal);
            Assert.IsFalse(optConsumed.CanUpgrade);
            Assert.IsFalse(optConsumed.CanPurify);
            Assert.IsFalse(RunPersistentEffects.CanPurifyAtRest(runQ));

            // 노드 완료 후에도 조회 결과 전부 false, 조회에 의한 RNG 소비 0
            Assert.IsTrue(RunProgression.TryCompleteNode(runQ, runQ.RunId, "F1-N8", out _));
            var optAfterComplete = RestFlow.Options(runQ, _data);
            Assert.IsFalse(optAfterComplete.CanHeal);
            Assert.IsFalse(optAfterComplete.CanUpgrade);
            Assert.IsFalse(optAfterComplete.CanPurify);
            Assert.IsFalse(runQ.EnsureRngStreams().HasStream(RngStreamKey.ForNodeBuff(1, 7, 0)));
            Assert.IsTrue(runQ.FloorDebuffs.Contains(dQ));
        }
    }
}
