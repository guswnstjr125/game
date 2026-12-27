using System;
using System.IO;
using System.Linq;
using DarkLegion.Core;
using DarkLegion.Data;
using NUnit.Framework;
using UnityEngine;

namespace DarkLegion.Editor.Tests
{
    /// <summary>
    /// IMP-044 Unity EditMode 공식 데이터 로드 및 빌드 전 검증 테스트 (TEST-07).
    /// 실제 DarkLegion/OfficialCatalog(JSON 16종)과 OfficialCatalog.xlsx를 OfficialRequired로 검증한다.
    /// </summary>
    public sealed class Imp044OfficialCatalogUnityTests
    {
        private static string UnityProjectRoot() => Path.GetFullPath(Path.Combine(Application.dataPath, ".."));

        [Test]
        public void Test07_UnityRuntimeLoader_LoadsOfficialCatalog16_672Rows_209Effects()
        {
            var product = OfficialCatalogRuntimeLoader.LoadRequired();
            Assert.IsNotNull(product);
            Assert.AreEqual(16, product.Raw.Schema.TableCounts.Count);
            Assert.AreEqual(672, product.Raw.Schema.TableCounts.Values.Sum());
            Assert.AreEqual(192, product.OfficialCardIds.Count);
            Assert.AreEqual(100, product.AllyMonsterIds.Count);
            Assert.AreEqual(209, product.EffectBindings.Count);
            Assert.AreEqual(25, product.Combat.Enemies.Count);
            Assert.AreEqual(25, product.Combat.Encounters.Count);
            Assert.AreEqual(5, product.Combat.BossPatterns.Count);
            Assert.AreEqual(16, product.Relics.All.Count);
            Assert.AreEqual(8, product.Events.Count);
            Assert.AreEqual(45, product.MapSlots.Count);
        }

        [Test]
        public void Test07_BuildPrecheck_OfficialRequired_MatchesExcelAndJson16()
        {
            var result = DesignDataBuildProcessor.EvaluateOfficialCatalog(UnityProjectRoot(), OfficialCatalogGateMode.OfficialRequired);
            Assert.IsTrue(result.IsSuccess, result.Message);
            Assert.IsFalse(result.OfficialCatalogAbsent);
            Assert.AreEqual(0, result.Errors.Count);
            Assert.AreEqual(0, result.Warnings.Count);
            Assert.AreEqual(672, result.Catalog.Schema.TableCounts.Values.Sum());
        }

        [Test]
        public void Test07_UnityRuntimeLoader_FailClosed_OnMissingDirectory()
        {
            string missing = Path.Combine(Path.GetTempPath(), "dl-unity-missing-" + Guid.NewGuid().ToString("N"));
            Assert.Throws<InvalidOperationException>(() => OfficialCatalogRuntimeLoader.LoadRequired(missing));
        }

        // ── FIX-02 CASE-01, CASE-02, CASE-04: 실제 RunMapView 제품 진입점 → 공식 런 시작 → 공식 전투 → 공식 보상 → 특수 전투·이벤트 ──

        [Test]
        public void Fix02_Case01_02_04_ActualRunMapView_OfficialRun_Battle_Rewards_SpecialEvent()
        {
            string saveDir = Path.Combine(Path.GetTempPath(), "dl-fix02-save-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(saveDir);
            var go = new GameObject("Fix02_RunMapView_Product");
            try
            {
                var viewType = Type.GetType("DarkLegion.UI.RunMapView, Assembly-CSharp", throwOnError: true);
                var view = go.AddComponent(viewType);
                viewType.GetProperty("SaveDirectory").SetValue(view, saveDir);

                // CASE-01: 실제 RunMapView.Start() (InitializeForProduct) → OfficialCatalogRuntimeLoader.LoadRequired()
                viewType.GetMethod("InitializeForProduct").Invoke(view, null);
                Assert.IsFalse((bool)viewType.GetProperty("HasInitializationError").GetValue(view),
                    (string)viewType.GetProperty("InitializationErrorText").GetValue(view));
                var official = (OfficialProductCatalog)viewType.GetProperty("OfficialCatalog").GetValue(view);
                Assert.IsNotNull(official, "RunMapView.Start가 공식 카탈로그를 로드해야 함");

                // 실제 BeginNewRun 경계 호출 → 공식 NEC 시작 구성 (HP 80, Crystal 3, 덱 10, 공식 5층 맵)
                viewType.GetMethod("StartOfficialRunForProduct").Invoke(view, new object[] { "NEC", null });
                Assert.IsFalse((bool)viewType.GetProperty("HasInitializationError").GetValue(view),
                    (string)viewType.GetProperty("InitializationErrorText").GetValue(view));
                var mapSession = (RunMapSession)viewType.GetProperty("ActiveMapSession").GetValue(view);
                Assert.IsNotNull(mapSession);
                Assert.AreSame(official, mapSession.Run.OfficialCatalog);
                Assert.AreEqual("NEC", mapSession.Run.StartClass);
                Assert.AreEqual(80, mapSession.Run.MaxHp);
                Assert.AreEqual(80, mapSession.Run.CurrentHp);
                Assert.AreEqual(3, mapSession.Run.StartCrystal);
                Assert.AreEqual(10, mapSession.Run.Deck.Count);
                Assert.IsTrue(mapSession.Run.Deck.All(c => c.CardId.StartsWith("RD15_C_", StringComparison.Ordinal)), "공식 시작 덱 10장");
                Assert.AreEqual(5, mapSession.Run.LastFloor);
                Assert.IsNotNull(mapSession.Run.Map);

                // CASE-02: 실제 RunMapSession.EnterBattle() → BattleScreenSession.Start() → RunBattle.StartOfficial()
                var battle = mapSession.EnterBattle();
                Assert.IsNotNull(battle);
                Assert.IsTrue(battle.Context.UsesOfficialCombat, "공식 적/인카운터 런타임 사용 (레거시 대체 없음)");
                Assert.AreSame(official.Cards, battle.Context.Cards);
                Assert.AreEqual(official.Combat.Encounter("ENC.F1.N1").EnemyIds.Count, battle.Context.Enemies.Count);
                Assert.IsTrue(battle.Context.Enemies.All(e => e.DataId.StartsWith("RD16-", StringComparison.Ordinal)), "공식 EnemyDef 사용");

                // 공식 카드 실행 경로 확인 (CardEffects.For(CardDefinition))
                var firstSkill = battle.Context.Player.Deck.Hand.FirstOrDefault(c => official.Cards.Get(c.CardId).Type == CardType.Skill);
                if (firstSkill != null)
                {
                    var def = official.Cards.Get(firstSkill.CardId);
                    Assert.IsNotNull(CardEffects.For(def));
                }

                // 전투 승리 후 RunMapSession.Result() → 공식 보상(골드·공식 카드 3택) 확인
                int safety = 0;
                while (battle.Context.Outcome == BattleOutcome.None && safety++ < 20)
                {
                    foreach (var e in battle.Context.Enemies.Where(x => !x.IsDead).ToArray())
                    {
                        battle.Context.Queue.EnqueueMain(new DamageAction
                        {
                            Source = battle.Context.Player,
                            Target = e,
                            BaseDamage = e.CurrentHP + 999,
                            IsDirectAttack = false
                        });
                    }
                    battle.Context.Queue.Process();
                    battle.Context.EvaluateOutcome();
                }
                Assert.AreEqual(BattleOutcome.Victory, battle.Context.Outcome);
                var resultView = mapSession.Result();
                Assert.AreEqual(BattleOutcome.Victory, resultView.Battle);
                Assert.AreEqual(BattleRewardEconomy.GoldFor(BattleRewardKind.Normal, 1), resultView.RewardGold);
                Assert.AreEqual(3, resultView.CardChoices.Length);
                Assert.IsTrue(resultView.CardChoices.All(id => id.StartsWith("RD15_C_NEC_", StringComparison.Ordinal)), "공식 NEC 클래스 보상 풀 사용");

                // CASE-04: 공식 이벤트 및 영혼 감옥 특수 전투 진입점 연결 확인
                int eventPos = Enumerable.Range(1, 9).First(p => mapSession.Run.Map.KindAt(1, p) == NodeKind.Event);
                mapSession.Run.StageIndex = eventPos - 1;
                var evRes = OfficialEventFlow.Enter(mapSession.Run, new GameDataLoadResult(), mapSession.Run.RunId, mapSession.Run.CurrentNodeId);
                Assert.IsTrue(evRes.Ok, evRes.Reason);
                Assert.IsTrue(official.Events.ContainsKey(evRes.EventId));

                var special = BattleScreenSession.StartForced(mapSession.Run, null);
                Assert.IsTrue(special.Context.UsesOfficialCombat);
                Assert.AreEqual(official.Combat.Encounter("ENC.F1.N3").EnemyIds.Count, special.Context.Enemies.Count);
                special.Context.CloseSession();
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
                if (Directory.Exists(saveDir))
                    Directory.Delete(saveDir, recursive: true);
            }
        }

        // ── FIX-02 CASE-03: 공식 데이터 누락 시 실제 RunMapView 제품 시작 차단 (레거시 자동 fallback 금지) ──

        [Test]
        public void Fix02_Case03_ActualRunMapView_MissingOfficialCatalog_BlocksRunStart_NoLegacyFallback()
        {
            string saveDir = Path.Combine(Path.GetTempPath(), "dl-fix02-miss-save-" + Guid.NewGuid().ToString("N"));
            string missingCatalog = Path.Combine(Path.GetTempPath(), "dl-fix02-missing-cat-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(saveDir);
            var go = new GameObject("Fix02_RunMapView_Missing");
            try
            {
                var viewType = Type.GetType("DarkLegion.UI.RunMapView, Assembly-CSharp", throwOnError: true);
                var view = go.AddComponent(viewType);
                viewType.GetProperty("SaveDirectory").SetValue(view, saveDir);
                viewType.GetField("OfficialCatalogDirectory").SetValue(view, missingCatalog);

                viewType.GetMethod("InitializeForProduct").Invoke(view, null);
                Assert.IsTrue((bool)viewType.GetProperty("HasInitializationError").GetValue(view), "누락 시 오류 상태여야 함");
                Assert.IsNull(viewType.GetProperty("OfficialCatalog").GetValue(view), "부분 초기화 카탈로그 없음");

                // 신규 런 시작 시도 → 차단되며 저장 파일/런 세션 생성 금지
                viewType.GetMethod("StartOfficialRunForProduct").Invoke(view, new object[] { "NEC", null });
                Assert.IsNull(viewType.GetProperty("ActiveMapSession").GetValue(view), "런 시작 차단 확인");
                Assert.IsFalse(File.Exists(Path.Combine(saveDir, LegacySaveFiles.RunFileName)), "잘못된 레거시 런 저장 금지");
                Assert.IsFalse(File.Exists(Path.Combine(saveDir, OfficialRunCheckpointStore.FileName)), "잘못된 공식 런 저장 금지");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
                if (Directory.Exists(saveDir))
                    Directory.Delete(saveDir, recursive: true);
            }
        }

        // ── FIX-05 & FIX-07 Unity 실제 RunMapView 제품 경계 검증 ──

        [Test]
        public void Fix05_07_ActualRunMapView_PreservesTutorialCondition_AndBlocksIncompatibleLegacySaveWithoutDeletion()
        {
            string saveDir = Path.Combine(Path.GetTempPath(), "dl-fix0507-save-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(saveDir);
            var go = new GameObject("Fix0507_RunMapView");
            try
            {
                var viewType = Type.GetType("DarkLegion.UI.RunMapView, Assembly-CSharp", throwOnError: true);
                var view = go.AddComponent(viewType);
                viewType.GetProperty("SaveDirectory").SetValue(view, saveDir);
                viewType.GetMethod("InitializeForProduct").Invoke(view, null);
                Assert.IsFalse((bool)viewType.GetProperty("HasInitializationError").GetValue(view));

                // FIX-05: 최초 NEC 런 → TutorialEnabled == true, 1층 1노드에서 공식 튜토리얼 정상 동작
                viewType.GetMethod("StartOfficialRunForProduct").Invoke(view, new object[] { "NEC", null });
                var mapSession = (RunMapSession)viewType.GetProperty("ActiveMapSession").GetValue(view);
                Assert.IsTrue(mapSession.Run.TutorialEnabled, "최초 NEC 런은 기존 튜토리얼 조건을 보존해야 함");
                var battle = mapSession.EnterBattle();
                Assert.IsTrue(battle.Context.IsTutorial);
                Assert.AreEqual("RD15_C_NEC_SM01", battle.Capture().HighlightCardId);
                battle.Context.CloseSession();

                // FIX-07: 기존 레거시 저장을 RunMapView.Resume으로 재개 시도 → 차단되고 원본 저장 파일 보존
                var legacyRun = RunFlow.NewRun("LEGACY-SAVE-01", 99, "NEC", 80, BattleScreenSession.NecStartDeck, new[] { BattleScreenSession.StartRelicId });
                var legacySave = RunSave.Capture(legacyRun, RunSavePhase.Map);
                string legacyPath = Path.Combine(saveDir, LegacySaveFiles.RunFileName);
                string legacyJson = SaveJson.Write(legacySave);
                File.WriteAllText(legacyPath, legacyJson);

                viewType.GetMethod("ResumeForProduct").Invoke(view, new object[] { legacySave });
                Assert.IsTrue((bool)viewType.GetProperty("HasInitializationError").GetValue(view), "레거시 저장은 공식 런으로 승격되지 않고 차단되어야 함");
                Assert.IsTrue(File.Exists(legacyPath), "차단 시 원본 저장 파일은 삭제되지 않고 보존되어야 함");
                Assert.AreEqual(legacyJson, File.ReadAllText(legacyPath), "원본 저장 파일 내용 무변경 보존");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
                if (Directory.Exists(saveDir))
                    Directory.Delete(saveDir, recursive: true);
            }
        }
    }
}
