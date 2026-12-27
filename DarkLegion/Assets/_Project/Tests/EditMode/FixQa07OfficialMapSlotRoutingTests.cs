using System;
using System.IO;
using System.Linq;
using DarkLegion.Core;
using NUnit.Framework;

namespace DarkLegion.Tests.EditMode
{
    /// <summary>
    /// FIX-QA-07 (#383, F-RQ04-01) 공식 MapSlotTemplate 45슬롯과 런타임 노드 분류·진입 경로 정합 회귀 테스트.
    /// </summary>
    [Category("FIX_QA_07")]
    public class FixQa07OfficialMapSlotRoutingTests
    {
        private static string RepoRoot()
        {
            string dir = TestContext.CurrentContext.TestDirectory;
            while (!string.IsNullOrEmpty(dir))
            {
                if (Directory.Exists(Path.Combine(dir, "DarkLegion", "OfficialCatalog"))) return dir;
                dir = Directory.GetParent(dir)?.FullName;
            }
            throw new DirectoryNotFoundException("Repository root containing DarkLegion/OfficialCatalog not found.");
        }

        private static OfficialProductCatalog LoadOfficial() =>
            OfficialProductCatalog.LoadRequired(Path.Combine(RepoRoot(), "DarkLegion", "OfficialCatalog"));

        private static GameDataLoadResult LoadDesignData() => StageOneBattleSim.Loaded();

        private static RunStartProfile DefaultProfile() => RunStartProfile.FromMeta(new MetaSaveDTO());

        [Test]
        public void T01_F1N4_OfficialRun_MatchesMapSlotTemplateRestOrEvent_AndNeverRoutesToBattle()
        {
            var official = LoadOfficial();
            var data = LoadDesignData();

            bool sawRestAtF1N4 = false;
            bool sawEventAtF1N4 = false;
            for (long seed = 1; seed <= 30; seed++)
            {
                var start = official.TryStartOfficialRun($"FIXQA07-F1N4-{seed}", seed, "NEC", DefaultProfile());
                Assert.AreEqual(RunStartStatus.Started, start.Status);
                var run = start.Run;
                Assert.IsNotNull(run.Map, "공식 런은 45슬롯 공식 맵을 보유해야 한다");

                run.Floor = 1;
                run.StageIndex = 3; // F1-N4 (position 4)
                var expectedKind = run.Map.KindAt(1, 4);
                Assert.That(expectedKind, Is.EqualTo(NodeKind.Rest).Or.EqualTo(NodeKind.Event),
                    "공식 MapSlotTemplate NODE.F1.P4는 RestOrEvent다");

                // 핵심 재현 지점: RunMap.KindOf(run) 및 RunMapSession.Capture()가 Battle을 반환하면 F-RQ04-01 결함
                Assert.AreEqual(expectedKind, RunMap.KindOf(run), $"seed={seed} F1-N4 RunMap.KindOf 불일치");
                var session = new RunMapSession(run, data);
                var f1n4View = session.Capture().Nodes.Single(n => n.Floor == 1 && n.Node == 4);
                Assert.AreEqual(expectedKind, f1n4View.Kind, $"seed={seed} F1-N4 RunMapSession 표시 유형 불일치");
                Assert.AreNotEqual(NodeKind.Battle, f1n4View.Kind, "F1-N4는 Battle로 표시되어서는 안 된다");

                // 비전투 슬롯에서는 EnterBattle이 전투 진입 전 단계에서 거부되어야 하며 encounterId 예외가 나지 않아야 한다
                var ex = Assert.Throws<InvalidOperationException>(() => session.EnterBattle());
                Assert.That(ex.Message, Does.Not.Contain("encounterId"),
                    "비전투 슬롯 F1-N4에서 OfficialProductCatalog.EncounterIdAt가 호출되어서는 안 된다");

                if (expectedKind == NodeKind.Rest) sawRestAtF1N4 = true;
                if (expectedKind == NodeKind.Event) sawEventAtF1N4 = true;
            }

            Assert.IsTrue(sawRestAtF1N4, "RestOrEvent 시드 분포에서 F1-N4 Rest 분기 확인");
            Assert.IsTrue(sawEventAtF1N4, "RestOrEvent 시드 분포에서 F1-N4 Event 분기 확인");
        }

        [Test]
        public void T02_All45OfficialMapSlots_MatchMapSlotTemplateAndRuntimeKind_AcrossSeeds()
        {
            var official = LoadOfficial();
            var data = LoadDesignData();
            Assert.AreEqual(45, official.MapSlots.Count, "공식 MapSlotTemplate 45행 유지");

            for (long seed = 1; seed <= 20; seed++)
            {
                var run = official.TryStartOfficialRun($"FIXQA07-45-{seed}", seed, "NEC", DefaultProfile()).Run;
                var session = new RunMapSession(run, data);
                var views = session.Capture().Nodes;
                Assert.AreEqual(45, views.Length, "공식 5층 × 9노드 = 45노드");

                foreach (var slot in official.MapSlots)
                {
                    var runtimeKind = RunMap.KindOf(run, slot.Floor, slot.Position);
                    var view = views.Single(v => v.Floor == slot.Floor && v.Node == slot.Position);
                    Assert.AreEqual(run.Map.KindAt(slot.Floor, slot.Position), runtimeKind,
                        $"seed={seed} {slot.Id} RunMap.KindOf != run.Map.KindAt");
                    Assert.AreEqual(runtimeKind, view.Kind, $"seed={seed} {slot.Id} UI 스냅샷 불일치");

                    switch (slot.Kind)
                    {
                        case "Battle":
                            Assert.AreEqual(NodeKind.Battle, runtimeKind, slot.Id);
                            Assert.IsFalse(string.IsNullOrEmpty(official.EncounterIdAt(slot.Floor, slot.Position)), slot.Id);
                            break;
                        case "Elite":
                            Assert.AreEqual(NodeKind.Elite, runtimeKind, slot.Id);
                            Assert.IsFalse(string.IsNullOrEmpty(official.EncounterIdAt(slot.Floor, slot.Position)), slot.Id);
                            break;
                        case "Boss":
                            Assert.AreEqual(NodeKind.Boss, runtimeKind, slot.Id);
                            Assert.IsFalse(string.IsNullOrEmpty(official.EncounterIdAt(slot.Floor, slot.Position)), slot.Id);
                            break;
                        case "Rest":
                            Assert.AreEqual(NodeKind.Rest, runtimeKind, slot.Id);
                            Assert.IsTrue(string.IsNullOrEmpty(slot.EncounterId), slot.Id);
                            break;
                        case "Shop":
                            Assert.AreEqual(NodeKind.Shop, runtimeKind, slot.Id);
                            Assert.IsTrue(string.IsNullOrEmpty(slot.EncounterId), slot.Id);
                            break;
                        case "RestOrEvent":
                            Assert.That(runtimeKind, Is.EqualTo(NodeKind.Rest).Or.EqualTo(NodeKind.Event), slot.Id);
                            Assert.IsTrue(string.IsNullOrEmpty(slot.EncounterId), slot.Id);
                            break;
                        default:
                            Assert.Fail($"예상하지 못한 공식 슬롯 유형: {slot.Kind} ({slot.Id})");
                            break;
                    }
                }
            }
        }

        [Test]
        public void T03_OfficialMidRestSlot_RestScreenSessionAcceptsAndCompletes()
        {
            var official = LoadOfficial();
            var data = LoadDesignData();

            RunState restRun = null;
            for (long seed = 1; seed <= 30; seed++)
            {
                var candidate = official.TryStartOfficialRun($"FIXQA07-REST-{seed}", seed, "NEC", DefaultProfile()).Run;
                if (candidate.Map.KindAt(1, 4) == NodeKind.Rest)
                {
                    restRun = candidate;
                    break;
                }
            }
            Assert.IsNotNull(restRun, "F1-N4가 중간 휴식으로 결정되는 시드를 찾아야 한다");
            restRun.Floor = 1;
            restRun.StageIndex = 3; // F1-N4
            restRun.CurrentHp = 50;

            Assert.AreEqual(NodeKind.Rest, RunMap.KindOf(restRun));
            Assert.IsTrue(OfficialRestFlow.IsOfficialRestNode(restRun, "F1-N4"));
            // 공식 휴식 경로(OfficialRestFlow)에서 F1-N4 휴식 회복이 정상 동작해야 한다
            Assert.IsTrue(OfficialRestFlow.TryEnterOrGetSession(restRun, restRun.RunId, "F1-N4", out var restSession, out var openStatus),
                openStatus.ToString());
            Assert.IsTrue(OfficialRestFlow.TryHeal(restRun, restRun.RunId, "F1-N4", restSession.SessionId, out _, out var healStatus),
                healStatus.ToString());
            Assert.Greater(restRun.CurrentHp, 50);
        }

        [Test]
        public void T04_OfficialBattleEliteBossSlots_EnterOfficialBattle_AndNonBattleFailsClosed()
        {
            var official = LoadOfficial();
            var data = LoadDesignData();
            var run = official.TryStartOfficialRun("FIXQA07-BATTLE", 4401, "NEC", DefaultProfile()).Run;
            var session = new RunMapSession(run, data);

            // F1-N1 Battle, F1-N5 Elite, F1-N9 Boss
            foreach (int stageIndex in new[] { 0, 4, 8 })
            {
                run.Floor = 1;
                run.StageIndex = stageIndex;
                var battleSession = session.EnterBattle();
                Assert.IsNotNull(battleSession);
                Assert.IsNotNull(battleSession.Context);
                Assert.IsTrue(battleSession.Context.LivingEnemyCount > 0 || battleSession.Context.Field.Boss != null);
                session = new RunMapSession(run, data);
            }

            // Fail-closed 계약 유지: 비전투 슬롯 F1-P4에 EncounterIdAt 직접 호출 시 예외 유지
            Assert.Throws<OfficialCombatDataException>(() => official.EncounterIdAt(1, 4));
        }

        [Test]
        public void T05_OfficialEventAndShopSlots_EnterNormally_AcrossFloors()
        {
            var official = LoadOfficial();
            var data = LoadDesignData();

            RunState eventRun = null;
            for (long seed = 1; seed <= 30; seed++)
            {
                var candidate = official.TryStartOfficialRun($"FIXQA07-EVT-{seed}", seed, "NEC", DefaultProfile()).Run;
                if (candidate.Map.KindAt(1, 4) == NodeKind.Event)
                {
                    eventRun = candidate;
                    break;
                }
            }
            Assert.IsNotNull(eventRun);
            eventRun.Floor = 1;
            eventRun.StageIndex = 3; // F1-N4 Event
            Assert.AreEqual(NodeKind.Event, RunMap.KindOf(eventRun));
            var evtEnter = OfficialEventFlow.Enter(eventRun, data, eventRun.RunId, "F1-N4");
            Assert.IsTrue(evtEnter.Ok, evtEnter.Reason);
            Assert.IsFalse(string.IsNullOrWhiteSpace(evtEnter.EventId));

            // 2층 P6 Shop 진입 (공식 OfficialShopFlow)
            eventRun.Floor = 2;
            eventRun.StageIndex = 5; // F2-N6
            Assert.AreEqual(NodeKind.Shop, RunMap.KindOf(eventRun));
            Assert.IsTrue(OfficialShopFlow.TryEnterOrGetVisit(eventRun, eventRun.RunId, "F2-N6", official.RewardCards, official.Relics, out var shopVisit, out var shopStatus),
                $"공식 2층 P6 상점 진입 성공: {shopStatus}");
            Assert.IsNotNull(shopVisit);
        }

        [Test]
        public void T06_SaveRestore_WithAttachOfficialCatalog_PreservesDeterministicMap_AndCorruptedBattleEntryFailsClosed()
        {
            var official = LoadOfficial();
            var data = LoadDesignData();
            var run = official.TryStartOfficialRun("FIXQA07-SAVE", 4401, "NEC", DefaultProfile()).Run;
            run.Floor = 1;
            run.StageIndex = 3; // F1-N4
            var expectedKind = RunMap.KindOf(run);
            Assert.That(expectedKind, Is.EqualTo(NodeKind.Rest).Or.EqualTo(NodeKind.Event));

            // 정상 Map 체크포인트 저장 및 복원 + AttachOfficialCatalog
            var mapSave = RunSave.Capture(run, RunSavePhase.Map);
            var restored = RunSave.Restore(mapSave);
            restored.AttachOfficialCatalog(official);
            Assert.AreEqual(expectedKind, RunMap.KindOf(restored), "저장 복원 후에도 동일 시드 공식 맵 노드 유형 유지");

            // 수정 전 결함으로 생성된 F1-N4 BattleEntry 저장 상태는 임의 마이그레이션 없이 전투 진입 거부(fail-closed)
            var badBattleEntrySave = RunSave.Capture(run, RunSavePhase.BattleEntry);
            var badRestored = RunSave.Restore(badBattleEntrySave);
            badRestored.AttachOfficialCatalog(official);
            var badSession = new RunMapSession(badRestored, data);
            Assert.Throws<InvalidOperationException>(() => badSession.EnterBattle());
        }

        [Test]
        public void T07_LegacyRunWithoutOfficialCatalog_PreservesLegacyKindOfContract()
        {
            var legacy = RunFlow.NewRun("FIXQA07-LEGACY", 42, "NEC", 80, new[] { "NEC_MON_001" }, Array.Empty<string>(), mode: RunMode.FiveFloors);
            Assert.IsNull(legacy.OfficialCatalog);
            Assert.AreEqual(NodeKind.Battle, RunMap.KindOf(legacy, 1, 4), "레거시 비공식 런(OfficialCatalog == null) 기존 동작 유지");
            Assert.AreEqual(NodeKind.Event, RunMap.KindOf(legacy, 1, 6), "레거시 1층 6번 이벤트 유지");
            Assert.AreEqual(NodeKind.Shop, RunMap.KindOf(legacy, 2, 6), "레거시 2층 6번 상점 유지");
        }

        [Test]
        public void T08_PMF01_OfficialMidRest_OfficialRestFlow_HealsConfirmsContinuesAndCompletesNode()
        {
            var official = LoadOfficial();
            var data = LoadDesignData();

            RunState run = null;
            for (long seed = 1; seed <= 30; seed++)
            {
                var candidate = official.TryStartOfficialRun($"FIXQA07-MIDREST-{seed}", seed, "NEC", DefaultProfile()).Run;
                if (candidate.Map.KindAt(1, 4) == NodeKind.Rest)
                {
                    run = candidate;
                    break;
                }
            }
            Assert.IsNotNull(run, "F1-N4가 중간 휴식으로 결정되는 시드를 찾아야 한다");
            for (int i = 0; i < 3; i++)
            {
                string prev = run.CurrentNodeId;
                Assert.IsTrue(RunProgression.TryConfirmNodeEffect(run, run.RunId, prev, "FixQa07:" + prev, out _, out _, "FixQa07"));
                Assert.IsTrue(RunProgression.TryCompleteNode(run, run.RunId, prev, out _));
            }
            Assert.AreEqual("F1-N4", run.CurrentNodeId);
            run.CurrentHp = 50; // MaxHp 80, floor(80 * 0.30) = 24 -> 74

            Assert.IsTrue(OfficialRestFlow.TryEnterOrGetSession(run, run.RunId, "F1-N4", out var session, out var openSt), openSt.ToString());
            var preview = OfficialRestFlow.PreviewHeal(run);
            Assert.IsTrue(preview.CanHeal, "공식 중간 휴식 노드(F1-N4)에서 HP < MaxHp이면 회복 선택이 가능해야 한다");
            Assert.AreEqual(24, preview.Requested);
            Assert.AreEqual(74, run.CurrentHp + preview.Actual);

            Assert.IsTrue(OfficialRestFlow.TryHeal(run, run.RunId, "F1-N4", session.SessionId, out var healOutcome, out var healSt), healSt.ToString());
            Assert.AreEqual(50, healOutcome.HpBefore);
            Assert.AreEqual(74, healOutcome.HpAfter);
            Assert.AreEqual(74, run.CurrentHp);
            Assert.IsFalse(OfficialRestFlow.TryHeal(run, run.RunId, "F1-N4", session.SessionId, out _, out _), "중복 확정 차단");

            string tempDir = Path.Combine(Path.GetTempPath(), "dl_fixqa07_midrest_" + Guid.NewGuid().ToString("N"));
            try
            {
                var store = new OfficialRunCheckpointStore(tempDir);
                string mapJson = OfficialRunSave.ToJson(OfficialRunSave.Capture(run, OfficialRunSavePhase.Map));
                Assert.IsTrue(store.TryReplace(null, mapJson, official, out var diag), "공식 휴식 확정 후 Map 체크포인트 저장 성공: " + (diag?.Code + "@" + diag?.Stage + "/" + diag?.ExceptionType));
                Assert.AreEqual(OfficialCheckpointStatus.Ok, OfficialRunCheckpointSession.TryResume(store, official, out var resumed, out _, out _));
                Assert.AreEqual(OfficialRunSavePhase.Map, resumed.Phase);
                Assert.AreEqual(OfficialCheckpointStatus.Ok, resumed.TryCompleteNode(out _), "공식 TryCompleteNode로 F1-N4 노드 완료");
                Assert.AreEqual(OfficialRunSavePhase.Map, resumed.Phase);
                Assert.AreEqual(74, resumed.Run.CurrentHp);
                Assert.IsTrue(resumed.Run.IsNodeCompleted("F1-N4"));
                Assert.AreEqual("F1-N5", resumed.Run.CurrentNodeId);
                var mapSession = new RunMapSession(resumed.Run, data);
                Assert.IsTrue(mapSession.CanEnter(1, 5), "F1-N4 휴식 완료 후 F1-N5 진입 가능");
            }
            finally
            {
                if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true);
            }
        }

        [Test]
        public void T09_PMF01_OfficialPreBossP8Rest_OfficialRestFlow_HealsConfirmsAndUnlocksBoss()
        {
            var official = LoadOfficial();
            var data = LoadDesignData();
            var run = official.TryStartOfficialRun("FIXQA07-P8REST", 4401, "NEC", DefaultProfile()).Run;
            for (int i = 0; i < 7; i++)
            {
                string prev = run.CurrentNodeId;
                Assert.IsTrue(RunProgression.TryConfirmNodeEffect(run, run.RunId, prev, "FixQa07:" + prev, out _, out _, "FixQa07"));
                Assert.IsTrue(RunProgression.TryCompleteNode(run, run.RunId, prev, out _));
            }
            Assert.AreEqual("F1-N8", run.CurrentNodeId); // F1-N8 (보스 직전 공식 휴식)
            run.CurrentHp = 50;

            Assert.IsTrue(OfficialRestFlow.TryEnterOrGetSession(run, run.RunId, "F1-N8", out var session, out _));
            var preview = OfficialRestFlow.PreviewHeal(run);
            Assert.IsTrue(preview.CanHeal, "보스 직전 공식 휴식(P8)에서도 회복 선택 가능");
            Assert.AreEqual(24, preview.Requested);
            Assert.AreEqual(74, run.CurrentHp + preview.Actual);
            Assert.IsTrue(OfficialRestFlow.TryHeal(run, run.RunId, "F1-N8", session.SessionId, out _, out _));
            Assert.AreEqual(74, run.CurrentHp);

            string tempDir = Path.Combine(Path.GetTempPath(), "dl_fixqa07_p8rest_" + Guid.NewGuid().ToString("N"));
            try
            {
                var store = new OfficialRunCheckpointStore(tempDir);
                string mapJson = OfficialRunSave.ToJson(OfficialRunSave.Capture(run, OfficialRunSavePhase.Map));
                Assert.IsTrue(store.TryReplace(null, mapJson, official, out _));
                Assert.AreEqual(OfficialCheckpointStatus.Ok, OfficialRunCheckpointSession.TryResume(store, official, out var resumed, out _, out _));
                Assert.AreEqual(OfficialRunSavePhase.Map, resumed.Phase);
                Assert.AreEqual(OfficialCheckpointStatus.Ok, resumed.TryCompleteNode(out _));
                Assert.AreEqual("F1-N9", resumed.Run.CurrentNodeId);
                Assert.IsTrue(new RunMapSession(resumed.Run, data).CanEnter(1, 9), "F1-N8 휴식 완료 후 보스 노드 F1-N9 진입 가능");
            }
            finally
            {
                if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true);
            }
        }

        [Test]
        public void T10_PMF01_OfficialRest_FullHpAndFloorDebuff_PurifyAvailable_NoSoftLock()
        {
            var official = LoadOfficial();
            var run = official.TryStartOfficialRun("FIXQA07-FULLHP", 4401, "NEC", DefaultProfile()).Run;
            run.Floor = 1;
            run.StageIndex = 7; // F1-N8
            run.CurrentHp = run.MaxHp; // 80/80
            Assert.IsTrue(RunPersistentEffects.TryAcquireFloorDebuffFromEvent(
                run, SchemaInvariants.CrusadePressureId, "FIXQA07_DEBUFF", out var debuff, out _, purifiable: true));

            Assert.IsTrue(OfficialRestFlow.TryEnterOrGetSession(run, run.RunId, "F1-N8", out var session, out _));
            var preview = OfficialRestFlow.PreviewHeal(run);
            Assert.IsFalse(preview.CanHeal, "최대 HP에서는 회복 비활성");
            Assert.IsNotEmpty(OfficialRestFlow.PurifiableDebuffs(run), "정화 가능 층 디버프 보유 시 정화 활성");
            Assert.AreEqual(3, session.BuffCandidates.Count, "버프 선택 가능");
            Assert.IsFalse(OfficialRestFlow.TryHeal(run, run.RunId, "F1-N8", session.SessionId, out _, out _));
            Assert.IsTrue(OfficialRestFlow.TryPurifyFloorDebuff(run, run.RunId, "F1-N8", session.SessionId, debuff.InstanceSequence, out _, out _));
            Assert.IsTrue(RunProgression.TryCompleteNode(run, run.RunId, "F1-N8", out var completed));
            Assert.AreEqual(NodeCompleteStatus.Ok, completed.Status);
            Assert.AreEqual("F1-N9", run.CurrentNodeId);
        }

        [Test]
        public void T11_PMF02_SaveRestore_PreservesAll45OfficialMapSlots_AndDistinguishesRestoreVsCorruptedBattleEntry()
        {
            var official = LoadOfficial();
            var data = LoadDesignData();

            for (long seed = 1; seed <= 10; seed++)
            {
                var run = official.TryStartOfficialRun($"FIXQA07-SAVE45-{seed}", seed, "NEC", DefaultProfile()).Run;
                var before = official.MapSlots.ToDictionary(
                    s => (s.Floor, s.Position),
                    s => RunMap.KindOf(run, s.Floor, s.Position));

                var mapSave = RunSave.Capture(run, RunSavePhase.Map);
                var restored = RunSave.Restore(mapSave);
                restored.AttachOfficialCatalog(official);
                var views = new RunMapSession(restored, data).Capture().Nodes;
                Assert.AreEqual(45, views.Length);

                foreach (var slot in official.MapSlots)
                {
                    var expected = before[(slot.Floor, slot.Position)];
                    Assert.AreEqual(expected, RunMap.KindOf(restored, slot.Floor, slot.Position),
                        $"seed={seed} {slot.Id} 복원 후 RunMap.KindOf 불일치");
                    var view = views.Single(v => v.Floor == slot.Floor && v.Node == slot.Position);
                    Assert.AreEqual(expected, view.Kind, $"seed={seed} {slot.Id} 복원 후 RunMapSession 스냅샷 불일치");
                }
            }

            // S03: 오염된 F1-N4 BattleEntry 저장은 RunSave.Restore 자체는 성공하되, EnterBattle() 진입 단계에서 거부됨을 구분 검증
            var badRun = official.TryStartOfficialRun("FIXQA07-BAD-ENTRY", 4401, "NEC", DefaultProfile()).Run;
            badRun.Floor = 1;
            badRun.StageIndex = 3; // F1-N4
            var badSave = RunSave.Capture(badRun, RunSavePhase.BattleEntry);
            RunState badRestored = null;
            Assert.DoesNotThrow(() => badRestored = RunSave.Restore(badSave), "RunSave.Restore 자체는 스키마 유효 시 성공");
            badRestored.AttachOfficialCatalog(official);
            Assert.That(RunMap.KindOf(badRestored), Is.EqualTo(NodeKind.Rest).Or.EqualTo(NodeKind.Event));
            var badSession = new RunMapSession(badRestored, data);
            var ex = Assert.Throws<InvalidOperationException>(() => badSession.EnterBattle(), "EnterBattle 단계에서 비전투 슬롯 거부");
            Assert.That(ex.Message, Does.Not.Contain("encounterId"));
        }

        [Test]
        public void T12_PMF03_OfficialEventSlot_CompletesEndToEnd_AndUnlocksNextNode()
        {
            var official = LoadOfficial();
            var data = LoadDesignData();

            RunState run = null;
            for (long seed = 1; seed <= 30; seed++)
            {
                var candidate = official.TryStartOfficialRun($"FIXQA07-EVT-E2E-{seed}", seed, "NEC", DefaultProfile()).Run;
                if (candidate.Map.KindAt(1, 4) == NodeKind.Event)
                {
                    run = candidate;
                    break;
                }
            }
            Assert.IsNotNull(run, "F1-N4가 이벤트로 결정되는 시드를 찾아야 한다");
            run.Floor = 1;
            run.StageIndex = 3; // F1-N4

            var entered = OfficialEventFlow.Enter(run, data, run.RunId, "F1-N4");
            Assert.IsTrue(entered.Ok, $"공식 이벤트 진입 성공: {entered.Reason}");
            Assert.IsFalse(string.IsNullOrWhiteSpace(entered.EventId));

            var options = OfficialEventFlow.Options(run, data, run.RunId, "F1-N4");
            Assert.AreEqual(3, options.Count);
            // Option 3은 공식 이벤트의 안전 종료/선택 경로 (강제 전투·카드 추가 없이 효과 확정 ① 수행)
            var safeOpt = options.LastOrDefault(o => o.Enabled);
            Assert.IsNotNull(safeOpt, "활성 공식 이벤트 선택지가 최소 1개 이상 있어야 한다");

            var selected = OfficialEventFlow.Select(run, data, new OfficialEventRequest
            {
                RunId = run.RunId,
                NodeId = "F1-N4",
                Option = safeOpt.Option,
                SkipCard = true
            });
            Assert.IsTrue(selected.Ok, $"공식 이벤트 선택 확정 성공: {selected.Reason}");
            Assert.IsTrue(run.HasConfirmedNodeEffect("F1-N4"), "공식 이벤트 효과 확정 ① 기록");
            Assert.IsTrue(RunProgression.TryCompleteNode(run, run.RunId, "F1-N4", out var completion),
                $"공식 이벤트 노드 완료 ② 성공: {completion.Status}");

            var mapSave = RunSave.Capture(run, RunSavePhase.Map);
            var restored = RunSave.Restore(mapSave);
            restored.AttachOfficialCatalog(official);
            Assert.IsTrue(restored.IsNodeCompleted("F1-N4"));
            Assert.AreEqual("F1-N5", restored.CurrentNodeId);
            Assert.IsTrue(new RunMapSession(restored, data).CanEnter(1, 5), "F1-N4 공식 이벤트 완료 후 F1-N5 진입 가능");
        }

        [Test]
        public void T13_PMF03_OfficialShopRestore_PreservesOfficialCatalogAndShopState_CoreBoundary()
        {
            var official = LoadOfficial();
            var data = LoadDesignData();
            var run = official.TryStartOfficialRun("FIXQA07-SHOP-RESTORE", 4401, "NEC", DefaultProfile()).Run;
            run.Floor = 2;
            run.StageIndex = 5; // F2-N6 Shop

            string tempDir = Path.Combine(Path.GetTempPath(), "dl_fixqa07_shop_" + Guid.NewGuid().ToString("N"));
            try
            {
                var store = new OfficialRunCheckpointStore(tempDir);
                Assert.IsTrue(OfficialShopFlow.TryEnterOrGetVisit(run, run.RunId, "F2-N6", official.RewardCards, official.Relics, out var visit, out _));
                Assert.IsNotNull(visit);
                string json = OfficialRunSave.ToJson(OfficialRunSave.Capture(run, OfficialRunSavePhase.ShopOpen));
                Assert.IsTrue(store.TryReplace(null, json, official, out _));

                Assert.AreEqual(OfficialCheckpointStatus.Ok, OfficialRunCheckpointSession.TryResume(store, official, out var resumed, out _, out _));
                var restored = resumed.Run;
                var mapSession = new RunMapSession(restored, data);

                Assert.IsNotNull(restored.OfficialCatalog);
                Assert.AreEqual(NodeKind.Shop, RunMap.KindOf(restored, 2, 6));
                Assert.AreEqual(45, mapSession.Capture().Nodes.Length);
                foreach (var slot in official.MapSlots)
                    Assert.AreEqual(run.Map.KindAt(slot.Floor, slot.Position), RunMap.KindOf(restored, slot.Floor, slot.Position), slot.Id);
            }
            finally
            {
                if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true);
            }
        }
    }
}
