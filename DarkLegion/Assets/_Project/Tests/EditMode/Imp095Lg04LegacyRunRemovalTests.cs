using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using DarkLegion.Core;
using NUnit.Framework;

namespace DarkLegion.Tests.EditMode
{
    /// <summary>
    /// IMP-095 (#391) LG-04 레거시 런 흐름 및 영구 융합 제거 집중 검증 (REVISION-DESIGN-01 §15.2 LG-04, §7.10).
    /// 제거 심볼 부재, 공식 런 명령(OfficialRunCheckpointSession), 공식 상점·이벤트·휴식·포기·이어하기,
    /// 공식 전투 원소 융합(EleFusion) 보존 및 LG-05/LG-03 저장 경계 무손실 보존을 검증한다.
    /// </summary>
    [Category("IMP_095_LG04")]
    public sealed class Imp095Lg04LegacyRunRemovalTests
    {
        private const string OfficialContentFingerprint =
            "8a57833b3a778e0e0dae8c2154ee8242ef5b986c3cfb4110d301829e83af863f";

        private OfficialProductCatalog _official;
        private GameDataLoadResult _data;

        [SetUp]
        public void SetUp()
        {
            _official = OfficialBattleFixture.Catalog;
            _data = GameDataLoader.Load(StageOneBattleSim.Data());
        }

        [Test]
        public void RemovedLg04TypesAndMethods_AreAbsentFromCoreAssembly()
        {
            const BindingFlags any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
            var core = typeof(RunState).Assembly;

            // 제거된 레거시 타입
            foreach (var typeName in new[]
            {
                "DarkLegion.Core.EventFlow",
                "DarkLegion.Core.RunDeckRules",
                "DarkLegion.Core.ShopFlow",
                "DarkLegion.Core.ShopItemKind",
                "DarkLegion.Core.ShopOffer",
                "DarkLegion.Core.RestFlow",
                "DarkLegion.Core.RestOptions",
                "DarkLegion.Core.SanctuaryFlow",
                "DarkLegion.Core.ConsumableFlow",
                "DarkLegion.Core.FusionSystem",
                "DarkLegion.Core.FusionError",
                "DarkLegion.Core.FusionOutcome",
                "DarkLegion.Core.FusionRecord",
                "DarkLegion.Core.EventScreenSession",
                "DarkLegion.Core.EventScreenText",
                "DarkLegion.Core.EventCardView",
                "DarkLegion.Core.EventScreenSnapshot",
                "DarkLegion.Core.RestScreenSession",
                "DarkLegion.Core.RestScreenPhase",
                "DarkLegion.Core.RestScreenSnapshot",
                "DarkLegion.Core.ShopScreenSession",
                "DarkLegion.Core.ShopSnapshot",
                "DarkLegion.Core.ShopOfferView",
                "DarkLegion.Core.ShopRemovableCard",
                "DarkLegion.Core.ConsumableSlotView"
            })
            {
                Assert.IsNull(core.GetType(typeName), "LG-04 제거 대상 타입이 잔존한다: " + typeName);
            }

            // 제거된 레거시 메서드·멤버
            Assert.IsNull(typeof(RunFlow).GetMethod("Forfeit", any));
            Assert.IsNull(typeof(BattleContext).GetMethod("Fuse", any));
            Assert.IsNull(typeof(BattleContext).GetField("FusionHistory", any));
            Assert.IsNull(typeof(BattleContext).GetProperty("FusionHistory", any));
            Assert.IsNull(typeof(RunMapSession).GetMethod("VisitFusionSanctuary", any));
            Assert.IsNull(typeof(RunMapSession).GetMethod("EnterEvent", any));
            Assert.IsNull(typeof(RunMapSession).GetMethod("EnterRest", any));

            foreach (var storeMethod in new[]
            {
                "EnterShopAndPersist",
                "VisitFusionSanctuaryAndPersist",
                "BuyShopItemAndPersist",
                "RefreshShopAndPersist",
                "RemoveShopCardAndPersist",
                "LeaveShopAndPersist",
                "UseConsumableAndPersist",
                "UpdateMapAndPersist"
            })
            {
                Assert.IsNull(typeof(SaveFileStore).GetMethod(storeMethod, any), "LG-04 SaveFileStore 래퍼 잔존: " + storeMethod);
            }

            // 보존되어야 하는 공식·LG-05·#403 경계 타입
            Assert.IsNotNull(typeof(OfficialRunCheckpointSession));
            Assert.IsNotNull(typeof(OfficialEventFlow));
            Assert.IsNotNull(typeof(OfficialShopFlow));
            Assert.IsNotNull(typeof(OfficialRestFlow));
            Assert.IsNotNull(typeof(RunLifecycle).GetMethod("Forfeit", any));
            Assert.IsNotNull(core.GetType("DarkLegion.Core.FusionRules"));
            Assert.IsNotNull(typeof(FusionCatalog));
            Assert.IsNotNull(typeof(EventPool));
            Assert.IsNotNull(typeof(ShopCatalog));
            Assert.IsNotNull(typeof(RunSave));
            Assert.IsNotNull(typeof(SaveFileStore));
            Assert.IsNotNull(typeof(MetaProgression));
        }

        [Test]
        public void OfficialCheckpointSession_NewRunBattleRewardResumeAndForfeit_WorkEndToEnd()
        {
            string dir = Path.Combine(Path.GetTempPath(), "dl-lg04-ckpt-" + Guid.NewGuid().ToString("N"));
            try
            {
                var store = new OfficialRunCheckpointStore(dir);
                var profile = RunStartProfile.FromMeta(MetaSaveDTO.New());

                // 1) 공식 새 런 시작 및 Map 체크포인트 저장
                Assert.AreEqual(OfficialCheckpointStatus.Ok,
                    OfficialRunCheckpointSession.TryStartNew(store, _official, "LG04-RUN-01", 40401L, "NEC", profile, out var session, _data));
                Assert.AreEqual(OfficialRunSavePhase.Map, session.Phase);
                Assert.AreEqual("F1-N1", session.Run.CurrentNodeId);

                // 2) 공식 전투 진입 -> 승리 -> 보상 확정 -> 노드 완료 ②
                Assert.AreEqual(OfficialCheckpointStatus.Ok, session.TryEnterBattle(out var battle));
                Assert.AreEqual(OfficialRunSavePhase.BattleEntry, session.Phase);
                battle.StartPlayerTurn();
                battle.ExecuteJudgment(new JudgmentInputRecord("Lg04Win", battle.Player.EntityId), c =>
                {
                    foreach (var e in c.Enemies.Where(x => !x.IsDead).ToArray())
                        c.Queue.EnqueueMain(new DamageAction { Source = c.Player, Target = e, BaseDamage = 9999, IgnoreDefense = true, IgnoreShield = true });
                }, JudgmentInputKind.System);
                Assert.AreEqual(BattleOutcome.Victory, battle.Outcome);

                Assert.AreEqual(OfficialCheckpointStatus.Ok, session.TryFinishBattle(battle, out var offer));
                Assert.AreEqual(OfficialRunSavePhase.RewardPending, session.Phase);
                Assert.IsNotNull(offer);
                Assert.AreEqual(OfficialCheckpointStatus.Ok, session.TryConfirmReward(cardIndex: 0));
                Assert.AreEqual(OfficialCheckpointStatus.Ok, session.TryCompleteNode(out var done));
                Assert.AreEqual("F1-N2", done.NextNodeId);
                Assert.AreEqual(OfficialRunSavePhase.Map, session.Phase);

                // 3) 공식 Run v4 이어하기 (TryResume) 무결성 확인
                Assert.AreEqual(OfficialCheckpointStatus.Ok,
                    OfficialRunCheckpointSession.TryResume(store, _official, out var resumed, out var pendingSettle, out string resumeErr, _data),
                    resumeErr);
                Assert.IsNull(pendingSettle);
                Assert.AreEqual("LG04-RUN-01", resumed.Run.RunId);
                Assert.AreEqual("F1-N2", resumed.Run.CurrentNodeId);
                Assert.AreEqual(11, resumed.Run.Deck.Count);

                // 4) 공식 포기(TryForfeit -> RunLifecycle.Forfeit) -> SettlementPending 전환
                Assert.AreEqual(OfficialCheckpointStatus.Ok, resumed.TryForfeit());
                Assert.AreEqual(RunOutcome.Forfeit, resumed.Run.Outcome);
                Assert.AreEqual(OfficialRunSavePhase.SettlementPending, resumed.Phase);
                Assert.AreEqual(OfficialCheckpointStatus.SettlementPending,
                    OfficialRunCheckpointSession.TryResume(store, _official, out _, out var settleDto, out _, _data));
                Assert.IsNotNull(settleDto);
                Assert.AreEqual(RunOutcome.Forfeit, settleDto.Outcome);
            }
            finally
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        }

        [Test]
        public void OfficialShopCardRemoval_AndLethalLastCardConfirmation_WorkThroughCheckpointSession()
        {
            string dir = Path.Combine(Path.GetTempPath(), "dl-lg04-shop-" + Guid.NewGuid().ToString("N"));
            try
            {
                var store = new OfficialRunCheckpointStore(dir);
                Assert.AreEqual(OfficialCheckpointStatus.Ok,
                    OfficialRunCheckpointSession.TryStartNew(store, _official, "LG04-SHOP", 40402L, "NEC", RunStartProfile.FromMeta(MetaSaveDTO.New()), out var session, _data));

                // 2층 상점 F2-N6으로 이동해 일반 제거(30G, 방문당 1회) 확인
                session.Run.Floor = 2;
                session.Run.StageIndex = 5;
                session.Run.Gold = 100;
                Assert.AreEqual(OfficialCheckpointStatus.Ok, session.TryEnterShop(out var visit));
                int firstCardId = session.Run.Deck[0].InstanceId;
                int deckBefore = session.Run.Deck.Count;
                Assert.AreEqual(OfficialCheckpointStatus.Ok, session.TryRemoveShopCard(firstCardId, out var remRes));
                Assert.AreEqual(70, session.Run.Gold);
                Assert.AreEqual(deckBefore - 1, session.Run.Deck.Count);
                Assert.IsFalse(remRes.DefeatedByEmptyDeck);

                // 동일 방문 2회차 제거 차단
                Assert.AreEqual(OfficialCheckpointStatus.ActionRejected,
                    session.TryRemoveShopCard(session.Run.Deck[0].InstanceId, out _));
                Assert.AreEqual(OfficialCheckpointStatus.Ok, session.TryLeaveShop());
                Assert.AreEqual(OfficialCheckpointStatus.Ok, session.TryCompleteNode(out _));

                // 3층 상점 F3-N6에서 마지막 1장 치명 제거 확인 및 패배 전환
                session.Run.Floor = 3;
                session.Run.StageIndex = 5;
                foreach (var c in session.Run.Deck.Skip(1).ToArray()) Assert.IsTrue(session.Run.RemoveCard(c));
                Assert.AreEqual(1, session.Run.Deck.Count);
                Assert.AreEqual(OfficialCheckpointStatus.Ok, session.TryEnterShop(out _));
                int lastId = session.Run.Deck[0].InstanceId;

                Assert.AreEqual(OfficialCheckpointStatus.ActionRejected, session.TryRemoveShopCard(lastId, out var needConfirm));
                Assert.IsNotNull(needConfirm);
                Assert.IsTrue(needConfirm.NeedsLethalConfirmation);
                Assert.AreEqual(1, session.Run.Deck.Count);

                Assert.AreEqual(OfficialCheckpointStatus.Ok,
                    session.TryRemoveShopCard(lastId, out var lethalRes, confirmLethalRemoval: true, confirmationGeneration: needConfirm.ConfirmationGeneration));
                Assert.IsTrue(lethalRes.DefeatedByEmptyDeck);
                Assert.AreEqual(RunOutcome.Defeat, session.Run.Outcome);
                Assert.AreEqual(OfficialRunSavePhase.SettlementPending, session.Phase);
            }
            finally
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        }

        [Test]
        public void OfficialEvents_WanderMerchantAndAll8Events_ProduceOnlyOfficialCards()
        {
            var officialCardIds = new HashSet<string>(
                _official.Raw.Schema.RowsOf(SchemaTableNames.CardDef).Select(r => r.Str("id")),
                StringComparer.Ordinal);
            Assert.AreEqual(192, officialCardIds.Count);

            // EVT_WANDER_MERCHANT 선택지 1·2(#383): 공식 카드만 생성
            for (long seed = 1; seed <= 5; seed++)
            {
                var run = _official.TryStartOfficialRun("LG04-EVT-WM-" + seed, 40500L + seed, "NEC", RunStartProfile.FromMeta(MetaSaveDTO.New())).Run;
                int evtPos = Enumerable.Range(1, RunMap.NodesPerFloor).First(p => run.Map.KindAt(1, p) == NodeKind.Event);
                run.StageIndex = evtPos - 1;
                run.Gold = 50;
                run.NodeEventIds[run.CurrentNodeId] = "EVT_WANDER_MERCHANT";

                Assert.IsTrue(OfficialEventFlow.Enter(run, _data, run.RunId, run.CurrentNodeId).Ok);
                var opt2 = OfficialEventFlow.Select(run, _data, new OfficialEventRequest { RunId = run.RunId, NodeId = run.CurrentNodeId, Option = 2 });
                Assert.IsTrue(opt2.Ok, opt2.Reason);
                Assert.IsTrue(run.Deck.All(c => officialCardIds.Contains(c.CardId)), "방랑 상인 선택지 2 획득 카드가 공식 CardDef에 존재해야 한다");
            }

            // 공식 이벤트 8종 전체: HandlerRegistry 등록 및 공식 진입/선택 확인
            Assert.AreEqual(8, OfficialEventFlow.OfficialIds.Count());
            CollectionAssert.IsEmpty(HandlerRegistry.Missing(HandlerKind.Event, OfficialEventFlow.OfficialIds, StageOneBattleSim.Data()));
        }

        [Test]
        public void OfficialRest_ThreeOfficialOptionsWork_AndLegacyContinueOnlyAbsent()
        {
            var run = _official.TryStartOfficialRun("LG04-REST", 40601L, "NEC", RunStartProfile.FromMeta(MetaSaveDTO.New())).Run;
            run.Floor = 1;
            run.StageIndex = 7; // F1-N8 Rest
            run.CurrentHp = 50;

            Assert.IsTrue(OfficialRestFlow.TryEnterOrGetSession(run, run.RunId, "F1-N8", out var ses1, out _));
            Assert.IsTrue(OfficialRestFlow.TryHeal(run, run.RunId, "F1-N8", ses1.SessionId, out var healRes, out _));
            Assert.AreEqual(74, healRes.HpAfter);
            Assert.IsTrue(RunProgression.TryCompleteNode(run, run.RunId, "F1-N8", out _));

            // 2층 F2-N8: 공식 버프 획득
            run.Floor = 2;
            run.StageIndex = 7;
            Assert.IsTrue(OfficialRestFlow.TryEnterOrGetSession(run, run.RunId, "F2-N8", out var ses2, out _));
            Assert.IsTrue(OfficialRestFlow.TryAcquireBuff(run, run.RunId, "F2-N8", ses2.SessionId, NodeBuffIds.AllyAtk, out var buffRes, out _));
            Assert.AreEqual(NodeBuffIds.AllyAtk, buffRes.AcquiredBuff.DefinitionId);
            Assert.IsTrue(RunProgression.TryCompleteNode(run, run.RunId, "F2-N8", out _));

            // 3층 F3-N8: 공식 층 디버프 정화
            run.Floor = 3;
            run.StageIndex = 7;
            Assert.IsTrue(RunPersistentEffects.TryAcquireFloorDebuffFromEvent(run, SchemaInvariants.CrusadePressureId, "LG04_FD", out var fd, out _));
            Assert.IsTrue(OfficialRestFlow.TryEnterOrGetSession(run, run.RunId, "F3-N8", out var ses3, out _));
            Assert.IsTrue(OfficialRestFlow.TryPurifyFloorDebuff(run, run.RunId, "F3-N8", ses3.SessionId, fd.InstanceSequence, out _, out _));
            Assert.IsEmpty(run.FloorDebuffs);
        }

        [Test]
        public void OfficialBattleFusionEleFusion_WorksWithoutPermanentDeckMutation()
        {
            var run = _official.TryStartOfficialRun("LG04-ELE-FUS", 40701L, "ELE", RunStartProfile.FromMeta(new MetaSaveDTO
            {
                UnlockedClasses = { "NEC", "ELE" }
            })).Run;
            var deckIdsBefore = run.Deck.Select(c => (c.InstanceId, c.CardId)).ToArray();

            var battle = RunBattle.StartOfficial(run, _official);
            battle.StartPlayerTurn();
            battle.Player.CurrentCrystal = 10;

            // 공식 원소 융합 카드 + 레시피로 전장 융합 실행 (EleFusion / FusionRules 보존 확인)
            var fusionCardDef = _official.Raw.Schema.RowsOf(SchemaTableNames.CardDef)
                .Select(r => _official.Cards.Get(r.Str("id")))
                .First(c => c != null && c.IsFusionCard && c.FusionRecipeIds.Count > 0);
            string recipeId = fusionCardDef.FusionRecipeIds[0];
            Assert.IsTrue(_official.Fusion.TryGetRecipe(recipeId, out string matA, out string matB, out string resultId));
            var defA = _official.Cards.Get(matA);
            var defB = _official.Cards.Get(matB);
            var cardA = defA.CreateCard(battle.Player.Deck.NextInstanceId());
            var cardB = defB.CreateCard(battle.Player.Deck.NextInstanceId());
            battle.Player.Deck.AddToHand(cardA);
            battle.Player.Deck.AddToHand(cardB);
            battle.Player.CurrentCrystal = 10;
            Assert.AreEqual(PlayResult.Ok, battle.PlayCard(
                cardA,
                OfficialMonsterTraitRuntime.PreselectionOf(defA) == OfficialTraitPreselection.Enemy ? battle.Enemies[0] : null,
                SlotPosition.Front));
            Assert.AreEqual(PlayResult.Ok, battle.PlayCard(
                cardB,
                OfficialMonsterTraitRuntime.PreselectionOf(defB) == OfficialTraitPreselection.Enemy ? battle.Enemies[0] : null,
                SlotPosition.Middle));
            battle.Queue.Process();
            var mA = (RuntimeMonster)battle.Field.At(TeamType.Player, SlotPosition.Front);
            var mB = (RuntimeMonster)battle.Field.At(TeamType.Player, SlotPosition.Middle);

            var fusCard = fusionCardDef.CreateCard(battle.Player.Deck.NextInstanceId());
            battle.Player.Deck.AddToHand(fusCard);
            var resultDef = _official.Cards.Get(resultId);
            var playRes = battle.PlayCard(new CardPlay
            {
                Card = fusCard,
                Target = OfficialMonsterTraitRuntime.PreselectionOf(resultDef) == OfficialTraitPreselection.Enemy ? battle.Enemies[0] : null,
                Fusion = new FusionRequest { Mode = FusionMode.Field, RecipeId = recipeId, FieldMaterials = new[] { mA, mB } }
            });
            Assert.AreEqual(PlayResult.Ok, playRes, "공식 원소 전투 융합(FusionRules)은 정상 동작해야 한다");
            battle.Queue.Process();
            Assert.IsTrue(battle.Allies.Any(a => !a.IsDead && a.DataId == resultId), "융합 결과 몬스터 전장 소환");

            // 전투 승리 후 정산해도 영구 런 덱은 변하지 않는다 (영구 융합 제거)
            battle.ExecuteJudgment(new JudgmentInputRecord("Lg04EleWin", battle.Player.EntityId), c =>
            {
                foreach (var e in c.Enemies.Where(x => !x.IsDead).ToArray())
                    c.Queue.EnqueueMain(new DamageAction { Source = c.Player, Target = e, BaseDamage = 9999, IgnoreDefense = true, IgnoreShield = true });
            }, JudgmentInputKind.System);
            Assert.AreEqual(BattleOutcome.Victory, battle.Outcome);
            RunBattle.Finish(run, battle);

            CollectionAssert.AreEqual(deckIdsBefore, run.Deck.Select(c => (c.InstanceId, c.CardId)).ToArray(),
                "공식 전투 원소 융합은 런 영구 덱을 변경하지 않는다");
        }

        [Test]
        public void Lg05AndLg03SaveBoundary_PreservesLegacyV2DtosLosslessly_AndOfficialContentFingerprintUnchanged()
        {
            Assert.AreEqual(OfficialContentFingerprint, _official.ContentFingerprint, "DLCF1 공식 콘텐츠 지문 불변");
            Assert.AreEqual(192, _official.Raw.Schema.RowsOf(SchemaTableNames.CardDef).Count);
            Assert.AreEqual(16, _official.Raw.Schema.RowsOf(SchemaTableNames.RelicDef).Count);
            string repoDir = TestContext.CurrentContext.TestDirectory;
            while (!string.IsNullOrEmpty(repoDir) && !Directory.Exists(Path.Combine(repoDir, "DarkLegion", "OfficialText")))
                repoDir = Directory.GetParent(repoDir)?.FullName;
            var officialTexts = OfficialTextCatalog.Parse(File.ReadAllText(Path.Combine(repoDir, "DarkLegion", OfficialTextCatalog.RelativePath)));
            Assert.IsEmpty(officialTexts.Errors);
            Assert.AreEqual(679, officialTexts.Keys.Count);

            // LG-05 보존용 v2 DTO + LG-03 4개 Legacy* 필드 원문 왕복 확인
            var legacyRun = RunFlow.NewRun("LG04-V2-PRESERVE", 40801L, "NEC", 80, StageOneBattleSim.NecStartDeck, new[] { "REL_BLOOD_CHALICE" }, mode: RunMode.FiveFloors);
            legacyRun.StageIndex = 2;
            legacyRun.Deck[0].Upgraded = true;
            legacyRun.Shop = new ShopVisitDTO { StockIds = { "NEC_MON_001" }, PurchasedSlots = { 0 }, RefreshCount = 1 };
            var pendingPick = RunSave.CaptureEventPending(legacyRun, new EventPendingDTO
            {
                NodeId = "F1-N3",
                EventId = "EVT_BLOOD_ALTAR",
                Phase = EventScreenPhase.Picking,
                Outcome = new EventOutcome { NodeId = "F1-N3", EventId = "EVT_BLOOD_ALTAR", Option = 1, HpDelta = -20 },
                Choice = new EventChoice()
            });
            string rawPick = SaveJson.Write(pendingPick)
                .Replace("\"NeedsUpgradeChoice\":false", "\"NeedsUpgradeChoice\":true")
                .Replace("\"RandomUpgradeAfterSacrifice\":false", "\"RandomUpgradeAfterSacrifice\":true")
                .Replace("\"UpgradeInstanceId\":null", "\"UpgradeInstanceId\":2");
            Assert.AreEqual(rawPick, SaveJson.Write(SaveJson.Read(rawPick)), "LG-05/LG-03 레거시 v2 이벤트 Picking 원문 무손실 보존");

            var pendingRes = RunSave.CaptureEventPending(legacyRun, new EventPendingDTO
            {
                NodeId = "F1-N3",
                EventId = "EVT_BLOOD_ALTAR",
                Phase = EventScreenPhase.Result,
                Outcome = new EventOutcome { NodeId = "F1-N3", EventId = "EVT_BLOOD_ALTAR", Option = 1, HpDelta = -20, Confirmed = true },
                Choice = new EventChoice(),
                Result = new EventScreenResult { NodeId = "F1-N3", EventId = "EVT_BLOOD_ALTAR", Option = 1, Text = "완료", HpBefore = 80, HpAfter = 60, MaxHpBefore = 80, MaxHpAfter = 80, RunOutcome = RunOutcome.InProgress }
            });
            string raw = SaveJson.Write(pendingRes)
                .Replace("\"UpgradedCardIds\":[]", "\"UpgradedCardIds\":[\"NEC_SKL_003\"]");

            var parsed = SaveJson.Read(raw);
            Assert.AreEqual(raw, SaveJson.Write(parsed), "LG-05/LG-03 레거시 v2 이벤트 Result·상점·강화 DTO 원문 무손실 보존");
            Assert.AreEqual(OfficialCheckpointStatus.LegacyFormat,
                OfficialRunCheckpointStore.Classify(raw, _official, out _, out _),
                "공식 v4 체크포인트 저장소는 레거시 v2를 자동 변환하지 않고 LegacyFormat으로 분리한다");
        }
    }
}
