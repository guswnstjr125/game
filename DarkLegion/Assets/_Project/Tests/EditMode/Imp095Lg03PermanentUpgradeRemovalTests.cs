using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using DarkLegion.Core;
using NUnit.Framework;

namespace DarkLegion.Tests.EditMode
{
    /// <summary>
    /// IMP-095 (#391) LG-03 영구 카드 강화 레거시 제거 집중 검증 (REVISION-DESIGN-01 §15.2 LG-03).
    /// 제거 심볼 부재, 런타임 강화 배율·스탯 미적용, 공식 휴식 10곳·공식 이벤트 8종 스모크, RD-19 §2 및 v2 비변환 계약을 확인한다.
    /// </summary>
    [Category("IMP_095_LG03")]
    public class Imp095Lg03PermanentUpgradeRemovalTests
    {
        private GameDataLoadResult _data;

        [SetUp]
        public void SetUp()
        {
            _data = GameDataLoader.Load(StageOneBattleSim.Data());
        }

        [Test]
        public void RemovedLg03Symbols_AreAbsentByReflection()
        {
            const BindingFlags any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
            var coreAsm = typeof(RunState).Assembly;

            // LG-04에서 상위 레거시 타입 자체도 제거됨 (LG-03 심볼 부재 유지)
            Assert.IsNull(coreAsm.GetType("DarkLegion.Core.RunDeckRules"));
            Assert.IsNull(coreAsm.GetType("DarkLegion.Core.RestOptions"));
            Assert.IsNull(coreAsm.GetType("DarkLegion.Core.RestFlow"));
            Assert.IsNull(coreAsm.GetType("DarkLegion.Core.RestScreenPhase"));
            Assert.IsNull(coreAsm.GetType("DarkLegion.Core.RestCardView"));
            Assert.IsNull(coreAsm.GetType("DarkLegion.Core.RestScreenSession"));
            Assert.IsNull(coreAsm.GetType("DarkLegion.Core.RestScreenSnapshot"));
            Assert.IsNull(coreAsm.GetType("DarkLegion.Core.EventCardView"));
            Assert.IsNull(coreAsm.GetType("DarkLegion.Core.EventScreenSnapshot"));
            Assert.IsNull(coreAsm.GetType("DarkLegion.Core.EventScreenSession"));

            Assert.IsNull(typeof(RestScreenResult).GetField("Upgraded", any));
            Assert.IsNull(typeof(RestScreenResult).GetField("UpgradedInstanceId", any));
            Assert.IsNull(typeof(RestScreenResult).GetField("UpgradedCardId", any));

            Assert.IsNull(typeof(EventOutcome).GetField("NeedsUpgradeChoice", any));
            Assert.IsNull(typeof(EventOutcome).GetField("RandomUpgradeAfterSacrifice", any));
            Assert.IsNull(typeof(EventChoice).GetField("UpgradeInstanceId", any));
            Assert.IsNull(typeof(EventScreenResult).GetField("UpgradedCardIds", any));

            Assert.IsNull(typeof(CardDefinition).GetField("HasUpgrade", any));
            Assert.IsNull(typeof(CardDefinition).GetMethod("CostFor", any));
            Assert.IsNull(typeof(CardDefinition).GetMethod("CreateCard", new[] { typeof(int), typeof(bool) }));
            Assert.IsNull(typeof(CardDefinition).GetMethod("Param", new[] { typeof(string), typeof(bool), typeof(double) }));
            Assert.IsNull(typeof(RuntimeCard).GetProperty("Upgraded", any));
            Assert.IsNull(typeof(CardPlay).GetProperty("Upgraded", any));
            Assert.IsNull(typeof(MonsterFactory).GetMethod("StatsOf", new[] { typeof(CardDefinition), typeof(bool) }));
            Assert.IsNull(typeof(HandCardView).GetField("Upgraded", any));
            Assert.IsNull(typeof(CardInputOption).GetProperty("Upgraded", any));
        }

        [Test]
        public void RuntimeCardAndMonsterStats_IgnoreLegacyUpgradeDefinitionsAndMultipliers()
        {
            var ghoul = _data.Cards.Get("NEC_MON_002");
            Assert.IsNotNull(ghoul);
            Assert.IsTrue(ghoul.UpHp.HasValue, "레거시 SO 호환 데이터 필드는 #403까지 보존");
            var card = ghoul.CreateCard(1);
            Assert.AreEqual(ghoul.Cost, card.Cost);
            Assert.AreEqual((ghoul.Hp, ghoul.Atk, ghoul.Def), MonsterFactory.StatsOf(ghoul));

            var decay = _data.Cards.Get("NEC_SKL_003");
            Assert.IsNotNull(decay);
            Assert.AreEqual(decay.Cost, decay.CreateCard(2).Cost, "UpCost가 있어도 기본 비용만 사용");

            var whirl = _data.Cards.Get("NEC_ACT_003");
            Assert.IsNotNull(whirl);
            Assert.AreEqual(1.0, whirl.Param("DamageMult", 1.0), "DamageMult 강화 배율은 런타임에 미적용");

            // 실제 전투에서 죽음의 소용돌이(NEC_ACT_003)가 강화 배율(×1.2) 없이 기본 1.0배(현재 HP 그대로) 피해만 주는지 확인
            var ctx = new BattleContext(31) { Cards = _data.Cards, Fusion = _data.Fusion, EnemyKits = _data.EnemyKits };
            ctx.Player = new RuntimePlayer("P", 80, new RuntimeDeck(new RuntimeCard[0], ctx.Random));
            ctx.BeginTurn();
            ctx.Player.CurrentCrystal = 5;
            var ally = MonsterFactory.FromCard(ctx, _data.Cards.Get("NEC_MON_001"), _data.Cards.Get("NEC_MON_001").CreateCard(10));
            Assert.AreEqual(SummonResult.Placed, ctx.Field.TrySummonAlly(ally, SlotPosition.Front, ctx));
            ctx.Queue.Process();
            Assert.AreEqual(10, ally.MaxHP.FinalValue, "뼈 병사는 기본 HP 10만 사용");
            var enemy = new RuntimeEnemy("E1", "ENE_TEST", 30, 1, 0, false);
            Assert.IsTrue(ctx.Field.PlaceEnemy(enemy, SlotPosition.Front, ctx));
            var whirlCard = whirl.CreateCard(11);
            ctx.Player.Deck.AddToHand(whirlCard);
            Assert.AreEqual(PlayResult.Ok, ctx.PlayCard(whirlCard, null));
            ctx.Queue.Process();
            Assert.AreEqual(20, enemy.CurrentHP, "10 × 1.0 = 10 피해 (강화 ×1.2 미적용)");
        }

        [Test]
        public void OfficialRest_AllTenNodesAcrossFiveFloors_WorkWithoutPermanentUpgrade()
        {
            var meta = MetaSaveDTO.New();
            var start = ClassSelectionFlow.TryStartNewRun("RUN-LG03-REST10", 39103L, "NEC", RunStartProfile.FromMeta(meta));
            Assert.IsTrue(start.Started);
            var run = start.Run;
            Assert.IsNotNull(run.Map);

            int restNodesVerified = 0;
            for (int floor = 1; floor <= RunMapLayout.FloorCount; floor++)
            {
                int midPos = run.Map.MidRestPosition(floor);
                foreach (int pos in new[] { midPos, 8 })
                {
                    run.Floor = floor;
                    run.StageIndex = pos - 1;
                    string nodeId = run.CurrentNodeId;
                    Assert.IsTrue(OfficialRestFlow.IsOfficialRestNode(run, nodeId), nodeId + " 공식 휴식 노드");

                    Assert.IsTrue(OfficialRestFlow.TryEnterOrGetSession(run, run.RunId, nodeId, out var ses, out var enterStatus), $"{nodeId}: {enterStatus}");
                    if (restNodesVerified % 3 == 0)
                    {
                        run.CurrentHp = 40;
                        Assert.IsTrue(OfficialRestFlow.TryHeal(run, run.RunId, nodeId, ses.SessionId, out var healRes, out var st), $"{nodeId} heal: {st}");
                        Assert.Greater(healRes.Actual, 0);
                    }
                    else if (restNodesVerified % 3 == 1)
                    {
                        Assert.IsTrue(OfficialRestFlow.TryAcquireBuff(run, run.RunId, nodeId, ses.SessionId, NodeBuffIds.AllyAtk, out _, out var st), $"{nodeId} buff: {st}");
                    }
                    else
                    {
                        Assert.IsTrue(RunPersistentEffects.TryAcquireFloorDebuffFromEvent(run, SchemaInvariants.CrusadePressureId, "LG03_FD_" + nodeId, out var fd, out _));
                        Assert.IsTrue(OfficialRestFlow.TryPurifyFloorDebuff(run, run.RunId, nodeId, ses.SessionId, fd.InstanceSequence, out _, out var st), $"{nodeId} purify: {st}");
                    }

                    Assert.IsTrue(RunProgression.TryCompleteNode(run, run.RunId, nodeId, out var comp), nodeId + " 완료");
                    Assert.AreEqual(NodeCompleteStatus.Ok, comp.Status);
                    Assert.IsFalse(run.Deck.Any(c => c.Upgraded), nodeId + " 영구 강화 없음");
                    restNodesVerified++;
                }
            }
            Assert.AreEqual(10, restNodesVerified, "1~5층 공식 휴식 10곳 검증");
        }

        [Test]
        public void OfficialEvents_AllEightEvents_CompleteWithoutPermanentUpgrade()
        {
            Assert.AreEqual(8, OfficialEventFlow.OfficialIds.Count());
            int verified = 0;
            foreach (var eventId in OfficialEventFlow.OfficialIds)
            {
                var start = ClassSelectionFlow.TryStartNewRun("RUN-LG03-EVT-" + verified, 39200L + verified, "NEC", RunStartProfile.FromMeta(MetaSaveDTO.New()));
                Assert.IsTrue(start.Started);
                var run = start.Run;
                int eventFloor = 1;
                for (int f = 1; f <= RunMapLayout.FloorCount; f++)
                {
                    if (_data.Events.Floor(f).Any(e => e.id == eventId)) { eventFloor = f; break; }
                }
                run.Floor = eventFloor;
                int eventStage = -1;
                for (int i = 0; i < 9; i++)
                {
                    if (run.Map.KindAt(eventFloor, i + 1) == NodeKind.Event) { eventStage = i; break; }
                }
                Assert.GreaterOrEqual(eventStage, 0, $"{eventFloor}층 이벤트 노드 존재");
                run.StageIndex = eventStage;
                run.NodeEventIds[run.CurrentNodeId] = eventId;

                var entered = OfficialEventFlow.Enter(run, _data, run.RunId, run.CurrentNodeId);
                Assert.IsTrue(entered.Ok, $"{eventId}: {entered.Reason}");
                Assert.AreEqual(eventId, entered.EventId);

                // 안전한 떠나기/선택지 3으로 모든 8종 이벤트 진입·선택·노드 완료 무결성 및 영구 강화 0 확인
                var result = OfficialEventFlow.Select(run, _data, new OfficialEventRequest
                {
                    RunId = run.RunId,
                    NodeId = run.CurrentNodeId,
                    Option = 3
                });
                Assert.IsTrue(result.Ok, $"{eventId} opt3: {result.Reason}");
                Assert.IsFalse(run.Deck.Any(c => c.Upgraded), eventId + " 영구 강화 없음");
                verified++;
            }
            Assert.AreEqual(8, verified, "공식 이벤트 8종 스모크 완료");
        }

        [Test]
        public void LegacyV2UpgradeLevel_IsNotConverted_AndOfficialV4KeepsNoUpgradeContract()
        {
            // v2 레거시 저장의 UpgradeLevel 필드는 변환하지 않고 원문 보존 (REVISION-DESIGN-01 §15.2 LG-03)
            var legacy = RunFlow.NewRun("RUN-LG03-V2", 42, "NEC", 80, StageOneBattleSim.NecStartDeck, new[] { "REL_BLOOD_CHALICE" }, mode: RunMode.FiveFloors);
            legacy.Deck[0].Upgraded = true;
            string v2Json = SaveJson.Write(RunSave.Capture(legacy, RunSavePhase.Map));
            StringAssert.Contains("\"UpgradeLevel\":1", v2Json);
            var restoredV2 = RunSave.Restore(SaveJson.Read(v2Json));
            Assert.IsTrue(restoredV2.Deck[0].Upgraded, "v2 강화 필드 미변환 보존");

            // 전투 진입 시에도 강화 배율·스탯은 적용되지 않는다
            var battle = RunBattle.Start(restoredV2, _data);
            var def0 = _data.Cards.Get(restoredV2.Deck[0].CardId);
            var battleCard = battle.Player.Deck.DrawPile.Concat(battle.Player.Deck.Hand).Single(c => c.InstanceId == restoredV2.Deck[0].InstanceId);
            Assert.AreEqual(def0.Cost, battleCard.Cost, "전투 카드에 레거시 강화 비용 미적용");

            // 공식 Run v4 체크포인트 분류기는 레거시 v2 저장을 변환하지 않고 LegacyFormat으로 거부한다 (RD-19 §2·§10)
            var officialCatalog = OfficialBattleFixture.Catalog;
            var status = OfficialRunCheckpointStore.Classify(v2Json, officialCatalog, out var officialDto, out string error);
            Assert.AreEqual(OfficialCheckpointStatus.LegacyFormat, status);
            Assert.IsNull(officialDto);
            StringAssert.Contains("legacy RunSave v2 is not converted", error);
        }

        [Test]
        public void LegacyEventAndRestSaveContract_PreservesUpgradeFieldsWithoutLossOrWrongConfirmation()
        {
            var run = RunFlow.NewRun("RUN-LG03-SAVE-CASES", 39301L, "NEC", 80, StageOneBattleSim.NecStartDeck, new[] { "REL_BLOOD_CHALICE" }, mode: RunMode.FiveFloors);
            run.StageIndex = 2; // F1-N3 Event
            run.NodeEventIds[run.CurrentNodeId] = "EVT_BLOOD_ALTAR";

            // 1) 강화 정보 없는 기존 이벤트 저장: 정상 읽기·쓰기·복원 무손실
            run.Gold = 10;
            var normalBase = RunSave.CaptureEventPending(run, new EventPendingDTO
            {
                NodeId = "F1-N3",
                EventId = "EVT_WANDER_MERCHANT",
                Phase = EventScreenPhase.Picking,
                Outcome = new EventOutcome { NodeId = "F1-N3", EventId = "EVT_WANDER_MERCHANT", Option = 1, GoldDelta = -8, CardChoices = new List<string> { "NEC_MON_001", "NEC_MON_002", "NEC_SKL_003" }, CardChooseOne = true },
                Choice = new EventChoice { CardIndex = 0 }
            });
            string normalJson = SaveJson.Write(normalBase);
            var normalRead = SaveJson.Read(normalJson);
            Assert.AreEqual(normalJson, SaveJson.Write(normalRead), "사례 1: 비강화 이벤트 저장 원문 일치");
            Assert.AreEqual(normalJson, SaveJson.Write(RunSave.CaptureEventPending(RunSave.Restore(normalRead), normalRead.Reward.Event)), "사례 1: 복원 후 재캡처 무손실");

            // 공통 베이스 이벤트 Picking JSON 생성
            var pickBase = RunSave.CaptureEventPending(run, new EventPendingDTO
            {
                NodeId = "F1-N3",
                EventId = "EVT_BLOOD_ALTAR",
                Phase = EventScreenPhase.Picking,
                Outcome = new EventOutcome { NodeId = "F1-N3", EventId = "EVT_BLOOD_ALTAR", Option = 1, HpDelta = -20 },
                Choice = new EventChoice()
            });
            string pickBaseJson = SaveJson.Write(pickBase);

            // 2) NeedsUpgradeChoice=true 진행 중 저장: 유실 없음 + 재저장 무손실 + 영구 강화 미실행
            string needsUpgradeJson = pickBaseJson.Replace("\"NeedsUpgradeChoice\":false", "\"NeedsUpgradeChoice\":true");
            var needsUpgradeSave = SaveJson.Read(needsUpgradeJson);
            Assert.AreEqual(needsUpgradeJson, SaveJson.Write(needsUpgradeSave), "사례 2: NeedsUpgradeChoice=true 원문 보존");
            Assert.IsTrue(needsUpgradeSave.Reward.Event.LegacyNeedsUpgradeChoice);
            var needsUpgradeRun = RunSave.Restore(needsUpgradeSave);
            Assert.AreEqual(80, needsUpgradeRun.CurrentHp);
            Assert.AreEqual(needsUpgradeJson, SaveJson.Write(RunSave.CaptureEventPending(needsUpgradeRun, needsUpgradeSave.Reward.Event)), "사례 2: 재캡처 무손실");
            Assert.IsFalse(needsUpgradeRun.Deck.Any(c => c.Upgraded));

            // 3) RandomUpgradeAfterSacrifice=true 저장: 유실 없음 + 재저장 무손실 + 영구 강화 미실행
            var sacBase = RunSave.CaptureEventPending(run, new EventPendingDTO
            {
                NodeId = "F1-N3",
                EventId = "EVT_BLOOD_ALTAR",
                Phase = EventScreenPhase.Picking,
                Outcome = new EventOutcome { NodeId = "F1-N3", EventId = "EVT_BLOOD_ALTAR", Option = 2, NeedsSacrificeChoice = true },
                Choice = new EventChoice { SacrificeInstanceId = run.Deck[0].InstanceId }
            });
            string randUpgradeJson = SaveJson.Write(sacBase).Replace("\"RandomUpgradeAfterSacrifice\":false", "\"RandomUpgradeAfterSacrifice\":true");
            var randUpgradeSave = SaveJson.Read(randUpgradeJson);
            Assert.AreEqual(randUpgradeJson, SaveJson.Write(randUpgradeSave), "사례 3: RandomUpgradeAfterSacrifice=true 원문 보존");
            Assert.IsTrue(randUpgradeSave.Reward.Event.LegacyRandomUpgradeAfterSacrifice);
            var randUpgradeRun = RunSave.Restore(randUpgradeSave);
            Assert.AreEqual(10, randUpgradeRun.Deck.Count);
            Assert.IsFalse(randUpgradeRun.Deck.Any(c => c.Upgraded));

            // 4) UpgradeInstanceId 존재 저장: 유실 없음 + 재저장 무손실 + 영구 강화 미실행
            string upIdJson = pickBaseJson
                .Replace("\"NeedsUpgradeChoice\":false", "\"NeedsUpgradeChoice\":true")
                .Replace("\"UpgradeInstanceId\":null", "\"UpgradeInstanceId\":3");
            var upIdSave = SaveJson.Read(upIdJson);
            Assert.AreEqual(upIdJson, SaveJson.Write(upIdSave), "사례 4: UpgradeInstanceId=3 원문 보존");
            Assert.AreEqual(3, upIdSave.Reward.Event.LegacyUpgradeInstanceId);
            var upIdRun = RunSave.Restore(upIdSave);
            Assert.AreEqual(upIdJson, SaveJson.Write(RunSave.CaptureEventPending(upIdRun, upIdSave.Reward.Event)), "사례 4: 재캡처 무손실");
            Assert.IsFalse(upIdRun.Deck.Any(c => c.Upgraded));

            // 5) UpgradedCardIds가 비어 있지 않은 완료(Result) 저장: 유실 없음 + 재캡처 무손실
            var resBase = RunSave.CaptureEventPending(run, new EventPendingDTO
            {
                NodeId = "F1-N3",
                EventId = "EVT_BLOOD_ALTAR",
                Phase = EventScreenPhase.Result,
                Outcome = new EventOutcome { NodeId = "F1-N3", EventId = "EVT_BLOOD_ALTAR", Option = 1, HpDelta = -20, Confirmed = true },
                Choice = new EventChoice(),
                Result = new EventScreenResult { NodeId = "F1-N3", EventId = "EVT_BLOOD_ALTAR", Option = 1, Text = "완료", HpBefore = 80, HpAfter = 60, MaxHpBefore = 80, MaxHpAfter = 80, GoldBefore = 10, GoldAfter = 10, RunOutcome = RunOutcome.InProgress }
            });
            string upIdsJson = SaveJson.Write(resBase).Replace("\"UpgradedCardIds\":[]", "\"UpgradedCardIds\":[\"NEC_SKL_003\"]");
            var upIdsSave = SaveJson.Read(upIdsJson);
            Assert.AreEqual(upIdsJson, SaveJson.Write(upIdsSave), "사례 5: UpgradedCardIds 원문 보존");
            CollectionAssert.AreEqual(new[] { "NEC_SKL_003" }, upIdsSave.Reward.Event.LegacyUpgradedCardIds);
            var upIdsRun = RunSave.Restore(upIdsSave);
            Assert.AreEqual(upIdsJson, SaveJson.Write(RunSave.CaptureEventPending(upIdsRun, upIdsSave.Reward.Event)), "사례 5: 재캡처 무손실");
            Assert.IsFalse(upIdsRun.Deck.Any(c => c.Upgraded));

            // 6) 기존 강화 완료 휴식 저장: 원문 보존 + 영구 강화 재실행 없음
            var restRun = RunFlow.NewRun("RUN-LG03-REST-OLD", 39302L, "NEC", 80, StageOneBattleSim.NecStartDeck, new[] { "REL_BLOOD_CHALICE" }, mode: RunMode.FiveFloors);
            restRun.StageIndex = 7;
            restRun.Deck[0].Upgraded = true;
            var restSave = RunSave.Capture(restRun, RunSavePhase.Map);
            restSave.Phase = RunSavePhase.RestPending;
            restSave.Rest = new RestPendingDTO
            {
                NodeId = "F1-N8",
                Upgraded = true,
                HpBefore = 80,
                HpAfter = 80,
                MaxHp = 80,
                UpgradedInstanceId = restRun.Deck[0].InstanceId,
                UpgradedCardId = restRun.Deck[0].CardId
            };
            string restJson = SaveJson.Write(restSave);
            var restRead = SaveJson.Read(restJson);
            Assert.AreEqual(restJson, SaveJson.Write(restRead), "사례 6: 기존 강화 완료 휴식 저장 원문 보존");
            var restRestored = RunSave.Restore(restRead);
            Assert.AreEqual(1, restRestored.Deck.Count(c => c.Upgraded), "사례 6: 추가 강화 없음");
        }
    }
}
