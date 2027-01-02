using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using DarkLegion.Core;
using DarkLegion.Sim;
using NUnit.Framework;

namespace DarkLegion.Sim.Tests
{
    /// <summary>
    /// IMP-060 (#250) 공식 Core 시뮬레이터 기반·공통 정책·명령 무결성(PM-F05)·정책 불변성(PM-F06)·
    /// 결정적 상태 비교 및 재현성(PM-F07)·열거 및 오류 분류 완전성(PM-F08)·FV-01·함정(DC-TRP-12)·
    /// 공식 회귀 검증 및 기존 원시 실패 보존(PM-F01~04).
    /// Unity 비의존으로 실행되며, 공식 카탈로그(DLCF1)·공식 세션·공식 명령만 사용한다.
    /// </summary>
    [Category("IMP_060")]
    public sealed class Imp060OfficialSimulatorTests
    {
        private const string ExpectedOfficialFingerprint =
            "9dfbde9774018daee13fb9d773f5867767b78cabb5d9079d86b2ec2d10d20b9b";

        private static OfficialProductCatalog Official => DesignDataFiles.LoadOfficial();

        // ---------- V01 / V02 / V03: Unity 비의존 공식 카탈로그 및 Core 규칙 재사용 ----------

        [Test]
        public void V01_V02_OfficialCatalog_FingerprintAndCounts_MatchContract()
        {
            var sim = new OfficialCoreSimulator();
            var catalog = sim.Catalog;
            Assert.AreEqual(ExpectedOfficialFingerprint, catalog.ContentFingerprint);
            Assert.AreEqual(192, catalog.OfficialCardIds.Count);
            Assert.AreEqual(16, catalog.Relics.All.Count);
            Assert.AreEqual(45, catalog.MapSlots.Count);
            Assert.AreEqual(4, catalog.Classes.Count);
            CollectionAssert.AreEquivalent(new[] { "NEC", "ELE", "BEA", "HOL" }, catalog.Classes.Keys);
        }

        [TestCase("NEC", "RD17-S01")]
        [TestCase("ELE", "RD17-S02")]
        [TestCase("BEA", "RD17-S03")]
        [TestCase("HOL", "RD17-S04")]
        public void V02_V03_SingleBattle_UsesOfficialCatalogAndCoreRulesOnly(string classId, string expectedStarterRelic)
        {
            var sim = new OfficialCoreSimulator(Official);
            var policy = new MinimalOfficialTestPolicy();
            var result = sim.Run(new OfficialSimRequest
            {
                ClassId = classId,
                Seed = 2026,
                Scope = OfficialSimScope.SingleBattle,
                MaxFloor = 1
            }, policy);

            Assert.AreEqual(ExpectedOfficialFingerprint, result.ContentFingerprint);
            Assert.AreEqual(classId, result.ClassId);
            Assert.AreEqual(0, result.IllegalCommandAttempts);
            Assert.AreNotEqual(OfficialSimOutcome.SimulationError, result.Outcome, result.ErrorDetail);
            Assert.AreNotEqual(OfficialSimOutcome.IllegalCommand, result.Outcome, result.EndReason);
            Assert.That(result.Outcome, Is.EqualTo(OfficialSimOutcome.ScopeCompleted).Or.EqualTo(OfficialSimOutcome.Defeat));
            Assert.AreEqual(1, result.Battles.Count);
            Assert.AreEqual("ENC.F1.N1", result.Battles[0].EncounterId);
            Assert.AreEqual(80, result.FinalMaxHp);
            CollectionAssert.Contains(result.FinalRelicIds, expectedStarterRelic);

            var officialCardSet = new HashSet<string>(Official.OfficialCardIds, StringComparer.Ordinal);
            foreach (string cardId in result.FinalDeckCardIds)
                Assert.IsTrue(officialCardSet.Contains(cardId), "비공식 카드 혼입: " + cardId);
        }

        // ---------- PM-F05 (V01): 합법 명령 검증 우회 차단 (전체 14개 부정 유형) ----------

        [Test]
        public void PM_F05_CommandEqualityAndHashCode_VerifyAllExecutionArgumentsAndPickOrder()
        {
            var baseCmd = new OfficialSimCommand(
                OfficialSimCommandKind.PlayCard,
                "battle:play:10:RD15_C_NEC_SK01:E1,A1",
                cardInstanceId: 10,
                cardId: "RD15_C_NEC_SK01",
                cardInputType: CardInputType.EnemyAlly,
                pickKeys: new[] { "E1", "A1" },
                attackerUnitId: "A1",
                targetUnitId: "E1",
                choiceIndex: 1,
                targetId: "T1",
                removeCardInstanceId: 5,
                generation: 2);

            var identical = new OfficialSimCommand(
                OfficialSimCommandKind.PlayCard,
                "battle:play:10:RD15_C_NEC_SK01:E1,A1",
                cardInstanceId: 10,
                cardId: "RD15_C_NEC_SK01",
                cardInputType: CardInputType.EnemyAlly,
                pickKeys: new[] { "E1", "A1" },
                attackerUnitId: "A1",
                targetUnitId: "E1",
                choiceIndex: 1,
                targetId: "T1",
                removeCardInstanceId: 5,
                generation: 2);

            Assert.IsTrue(baseCmd.Equals(identical));
            Assert.AreEqual(baseCmd.GetHashCode(), identical.GetHashCode());

            // 동일 Key라도 실행 인자 중 단 하나라도 다르면 반드시 불일치
            var variants = new[]
            {
                new OfficialSimCommand(baseCmd.Kind, baseCmd.Key, cardInstanceId: 11, cardId: baseCmd.CardId, cardInputType: baseCmd.CardInputType, pickKeys: baseCmd.PickKeys, attackerUnitId: baseCmd.AttackerUnitId, targetUnitId: baseCmd.TargetUnitId, choiceIndex: baseCmd.ChoiceIndex, targetId: baseCmd.TargetId, removeCardInstanceId: baseCmd.RemoveCardInstanceId, generation: baseCmd.Generation),
                new OfficialSimCommand(baseCmd.Kind, baseCmd.Key, cardInstanceId: baseCmd.CardInstanceId, cardId: "RD15_C_NEC_SM01", cardInputType: baseCmd.CardInputType, pickKeys: baseCmd.PickKeys, attackerUnitId: baseCmd.AttackerUnitId, targetUnitId: baseCmd.TargetUnitId, choiceIndex: baseCmd.ChoiceIndex, targetId: baseCmd.TargetId, removeCardInstanceId: baseCmd.RemoveCardInstanceId, generation: baseCmd.Generation),
                new OfficialSimCommand(baseCmd.Kind, baseCmd.Key, cardInstanceId: baseCmd.CardInstanceId, cardId: baseCmd.CardId, cardInputType: CardInputType.Enemy, pickKeys: baseCmd.PickKeys, attackerUnitId: baseCmd.AttackerUnitId, targetUnitId: baseCmd.TargetUnitId, choiceIndex: baseCmd.ChoiceIndex, targetId: baseCmd.TargetId, removeCardInstanceId: baseCmd.RemoveCardInstanceId, generation: baseCmd.Generation),
                new OfficialSimCommand(baseCmd.Kind, baseCmd.Key, cardInstanceId: baseCmd.CardInstanceId, cardId: baseCmd.CardId, cardInputType: baseCmd.CardInputType, pickKeys: new[] { "A1", "E1" }, attackerUnitId: baseCmd.AttackerUnitId, targetUnitId: baseCmd.TargetUnitId, choiceIndex: baseCmd.ChoiceIndex, targetId: baseCmd.TargetId, removeCardInstanceId: baseCmd.RemoveCardInstanceId, generation: baseCmd.Generation),
                new OfficialSimCommand(baseCmd.Kind, baseCmd.Key, cardInstanceId: baseCmd.CardInstanceId, cardId: baseCmd.CardId, cardInputType: baseCmd.CardInputType, pickKeys: baseCmd.PickKeys, attackerUnitId: "A2", targetUnitId: baseCmd.TargetUnitId, choiceIndex: baseCmd.ChoiceIndex, targetId: baseCmd.TargetId, removeCardInstanceId: baseCmd.RemoveCardInstanceId, generation: baseCmd.Generation),
                new OfficialSimCommand(baseCmd.Kind, baseCmd.Key, cardInstanceId: baseCmd.CardInstanceId, cardId: baseCmd.CardId, cardInputType: baseCmd.CardInputType, pickKeys: baseCmd.PickKeys, attackerUnitId: baseCmd.AttackerUnitId, targetUnitId: "E2", choiceIndex: baseCmd.ChoiceIndex, targetId: baseCmd.TargetId, removeCardInstanceId: baseCmd.RemoveCardInstanceId, generation: baseCmd.Generation),
                new OfficialSimCommand(baseCmd.Kind, baseCmd.Key, cardInstanceId: baseCmd.CardInstanceId, cardId: baseCmd.CardId, cardInputType: baseCmd.CardInputType, pickKeys: baseCmd.PickKeys, attackerUnitId: baseCmd.AttackerUnitId, targetUnitId: baseCmd.TargetUnitId, choiceIndex: 2, targetId: baseCmd.TargetId, removeCardInstanceId: baseCmd.RemoveCardInstanceId, generation: baseCmd.Generation),
                new OfficialSimCommand(baseCmd.Kind, baseCmd.Key, cardInstanceId: baseCmd.CardInstanceId, cardId: baseCmd.CardId, cardInputType: baseCmd.CardInputType, pickKeys: baseCmd.PickKeys, attackerUnitId: baseCmd.AttackerUnitId, targetUnitId: baseCmd.TargetUnitId, choiceIndex: baseCmd.ChoiceIndex, targetId: "T2", removeCardInstanceId: baseCmd.RemoveCardInstanceId, generation: baseCmd.Generation),
                new OfficialSimCommand(baseCmd.Kind, baseCmd.Key, cardInstanceId: baseCmd.CardInstanceId, cardId: baseCmd.CardId, cardInputType: baseCmd.CardInputType, pickKeys: baseCmd.PickKeys, attackerUnitId: baseCmd.AttackerUnitId, targetUnitId: baseCmd.TargetUnitId, choiceIndex: baseCmd.ChoiceIndex, targetId: baseCmd.TargetId, removeCardInstanceId: 6, generation: baseCmd.Generation),
                new OfficialSimCommand(baseCmd.Kind, baseCmd.Key, cardInstanceId: baseCmd.CardInstanceId, cardId: baseCmd.CardId, cardInputType: baseCmd.CardInputType, pickKeys: baseCmd.PickKeys, attackerUnitId: baseCmd.AttackerUnitId, targetUnitId: baseCmd.TargetUnitId, choiceIndex: baseCmd.ChoiceIndex, targetId: baseCmd.TargetId, removeCardInstanceId: baseCmd.RemoveCardInstanceId, generation: 3)
            };

            for (int i = 0; i < variants.Length; i++)
            {
                Assert.IsFalse(baseCmd.Equals(variants[i]), "variant #" + i + " must not equal baseCmd");
                Assert.IsFalse(variants[i].Equals(baseCmd), "symmetry failed for variant #" + i);
            }
        }

        [Test]
        public void PM_F05_BattleCommandTampering_SameKeyMutatedArgs_StaleCommand_AndForgedLegalList_AllBlockedWithZeroMutation()
        {
            var sim = new OfficialCoreSimulator(Official);
            var adapter = PrepareTwoAttackerBattle(sim, seed: 700);
            // 적 대상 선택이 필요한 공식 카드(PickKeys 존재)를 손패에 넣어 PickKeys 변조까지 검증한다.
            var targetedCard = adapter.Context.Cards.Ids
                .OrderBy(id => id, StringComparer.Ordinal)
                .Select(id => adapter.Context.Cards.Get(id))
                .First(d => d != null
                    && (string.Equals(d.Class, "COM", StringComparison.Ordinal) || string.Equals(d.Class, "NEC", StringComparison.Ordinal))
                    && CardInputFlow.TypeOf(d) == CardInputType.Enemy);
            var handCard = targetedCard.CreateCard(adapter.Context.Player.Deck.NextInstanceId());
            Assert.IsTrue(adapter.Context.Player.Deck.AddToHand(handCard));
            adapter.Context.Player.CurrentCrystal = 9;

            var legal = adapter.GetLegalCommands();
            var validPlay = legal.First(c => c.Kind == OfficialSimCommandKind.PlayCard && c.CardInstanceId == handCard.InstanceId);
            Assert.IsNotEmpty(validPlay.PickKeys, "대상 선택 카드의 PickKeys가 존재해야 한다");
            var validAttack = legal.First(c => c.Kind == OfficialSimCommandKind.Attack);

            var snapBefore = adapter.CaptureBattleStateSnapshot();
            var rngBefore = adapter.Context.Random.CaptureState();

            var tamperedCases = new (string label, OfficialSimCommand cmd)[]
            {
                // 1. 정상 카드 Key + 다른 CardInstanceId
                ("CardInstanceId", new OfficialSimCommand(validPlay.Kind, validPlay.Key, cardInstanceId: validPlay.CardInstanceId + 999, cardId: validPlay.CardId, cardInputType: validPlay.CardInputType, pickKeys: validPlay.PickKeys)),
                // 2. 정상 카드 Key + 다른 CardId
                ("CardId", new OfficialSimCommand(validPlay.Kind, validPlay.Key, cardInstanceId: validPlay.CardInstanceId, cardId: "RD15_C_NEC_SM01", cardInputType: validPlay.CardInputType, pickKeys: validPlay.PickKeys)),
                // 3. 정상 카드 Key + 다른 CardInputType
                ("CardInputType", new OfficialSimCommand(validPlay.Kind, validPlay.Key, cardInstanceId: validPlay.CardInstanceId, cardId: validPlay.CardId, cardInputType: CardInputType.NoTarget, pickKeys: validPlay.PickKeys)),
                // 4. 정상 카드 Key + 다른 PickKeys
                ("PickKeys", new OfficialSimCommand(validPlay.Kind, validPlay.Key, cardInstanceId: validPlay.CardInstanceId, cardId: validPlay.CardId, cardInputType: validPlay.CardInputType, pickKeys: new[] { "TAMPERED_TARGET" })),
                // 5. 정상 공격 Key + 다른 AttackerUnitId
                ("AttackerUnitId", new OfficialSimCommand(validAttack.Kind, validAttack.Key, attackerUnitId: "FAKE_ALLY", targetUnitId: validAttack.TargetUnitId)),
                // 6. 정상 공격 Key + 다른 TargetUnitId
                ("TargetUnitId", new OfficialSimCommand(validAttack.Kind, validAttack.Key, attackerUnitId: validAttack.AttackerUnitId, targetUnitId: "FAKE_ENEMY")),
                // 7. null 명령
                ("NullCommand", null),
                // 8. 존재하지 않는 Key
                ("UnknownKey", new OfficialSimCommand(OfficialSimCommandKind.PlayCard, "battle:play:nonexistent", cardInstanceId: 99999, cardId: "NO_SUCH_CARD"))
            };

            foreach (var (label, tampered) in tamperedCases)
            {
                var outcome = adapter.TryExecute(tampered, legal, out string detail);
                Assert.AreEqual(OfficialSimOutcome.IllegalCommand, outcome, $"[{label}] should be IllegalCommand but was {outcome} ({detail})");
                var cmp = OfficialStateComparer.CompareBattle(snapBefore, adapter.CaptureBattleStateSnapshot());
                Assert.IsTrue(cmp.IsEquivalent, $"[{label}] mutated Core state: {string.Join("; ", cmp.Differences)}");
                Assert.AreEqual(rngBefore, adapter.Context.Random.CaptureState(), $"[{label}] consumed RNG");
            }

            // 9. 외부 위조 legalCommands 목록 주입을 통한 실행 우회 시도 차단
            var forgedPlay = new OfficialSimCommand(
                validPlay.Kind,
                validPlay.Key,
                cardInstanceId: validPlay.CardInstanceId + 500,
                cardId: validPlay.CardId,
                cardInputType: validPlay.CardInputType,
                pickKeys: validPlay.PickKeys);
            var forgedLegalList = new List<OfficialSimCommand>(legal) { forgedPlay };
            var bypassOutcome = adapter.TryExecute(forgedPlay, forgedLegalList, out string bypassDetail);
            Assert.AreEqual(OfficialSimOutcome.IllegalCommand, bypassOutcome, bypassDetail);
            Assert.IsTrue(OfficialStateComparer.CompareBattle(snapBefore, adapter.CaptureBattleStateSnapshot()).IsEquivalent);
            Assert.AreEqual(rngBefore, adapter.Context.Random.CaptureState());

            // 10. 정식 명령 실행 후, 이전 상태에서만 합법이었던 카드 명령 재실행 시도 -> IllegalCommand + 상태·RNG 변화 0
            var execOk = adapter.TryExecute(validPlay, legal, out string okDetail);
            Assert.That(execOk, Is.Not.EqualTo(OfficialSimOutcome.IllegalCommand).And.Not.EqualTo(OfficialSimOutcome.SimulationError), okDetail);
            var snapAfterPlay = adapter.CaptureBattleStateSnapshot();
            var rngAfterPlay = adapter.Context.Random.CaptureState();
            var staleOutcome = adapter.TryExecute(validPlay, legal, out string staleDetail);
            Assert.AreEqual(OfficialSimOutcome.IllegalCommand, staleOutcome, staleDetail);
            Assert.IsTrue(OfficialStateComparer.CompareBattle(snapAfterPlay, adapter.CaptureBattleStateSnapshot()).IsEquivalent);
            Assert.AreEqual(rngAfterPlay, adapter.Context.Random.CaptureState());
        }

        [Test]
        public void PM_F05_RunCommandTampering_RewardShopRemoveAndStaleGeneration_AllBlockedWithZeroSaveMutation()
        {
            var sim = new OfficialCoreSimulator(Official);
            var basePolicy = new MinimalOfficialTestPolicy(skipShopPurchases: false);

            // 1. 정상 보상 Key + 변조 ChoiceIndex (BattleReward 단계)
            {
                var memFs = new SimMemoryFileSystem();
                int writesAtTamper = -1;
                var tamperReward = new InterceptingPolicy("test-tamper-reward", basePolicy, (state, legal) =>
                {
                    if (state.Phase != OfficialSimPhase.BattleReward) return null;
                    writesAtTamper = memFs.WriteOperationCount;
                    var valid = legal.First(c => c.Kind == OfficialSimCommandKind.ConfirmRewardCard);
                    return new OfficialSimCommand(valid.Kind, valid.Key, cardId: valid.CardId, choiceIndex: (valid.ChoiceIndex ?? 0) + 1);
                });
                var res = sim.Run(new OfficialSimRequest { ClassId = "NEC", Seed = 2026, Scope = OfficialSimScope.UpToFloor, MaxFloor = 1, MemoryFileSystem = memFs }, tamperReward);
                Assert.AreEqual(OfficialSimOutcome.IllegalCommand, res.Outcome, res.EndReason);
                Assert.AreEqual(1, res.IllegalCommandAttempts);
                Assert.AreEqual(writesAtTamper, memFs.WriteOperationCount, "거부된 보상 명령은 저장을 변경하면 안 된다");
            }

            // 2. 정상 상점 구매 Key + 변조 TargetId (2층 상점 F2-N3)
            {
                var memFs = new SimMemoryFileSystem();
                int writesAtTamper = -1;
                var tamperShopBuy = new InterceptingPolicy("test-tamper-shop-buy", basePolicy, (state, legal) =>
                {
                    if (state.Phase != OfficialSimPhase.Shop) return null;
                    var valid = legal.FirstOrDefault(c => c.Kind == OfficialSimCommandKind.ShopBuyOffer);
                    if (valid == null) return null;
                    writesAtTamper = memFs.WriteOperationCount;
                    return new OfficialSimCommand(valid.Kind, valid.Key, targetId: "FORGED_OFFER_ID", cardId: valid.CardId, generation: valid.Generation);
                });
                var res = sim.Run(new OfficialSimRequest { ClassId = "NEC", Seed = 2026, Scope = OfficialSimScope.UpToFloor, MaxFloor = 2, MemoryFileSystem = memFs }, tamperShopBuy);
                Assert.AreEqual(OfficialSimOutcome.IllegalCommand, res.Outcome, res.EndReason);
                Assert.AreEqual(1, res.IllegalCommandAttempts);
                Assert.AreEqual(writesAtTamper, memFs.WriteOperationCount, "거부된 상점 구매 명령은 저장을 변경하면 안 된다");
            }

            // 3. 정상 상점 제거 Key + 변조 RemoveCardInstanceId (2층 상점 F2-N3)
            {
                var memFs = new SimMemoryFileSystem();
                int writesAtTamper = -1;
                var tamperShopRemove = new InterceptingPolicy("test-tamper-shop-remove", basePolicy, (state, legal) =>
                {
                    if (state.Phase != OfficialSimPhase.Shop) return null;
                    var valid = legal.FirstOrDefault(c => c.Kind == OfficialSimCommandKind.ShopRemoveCard);
                    if (valid == null) return null;
                    writesAtTamper = memFs.WriteOperationCount;
                    return new OfficialSimCommand(valid.Kind, valid.Key, cardInstanceId: valid.CardInstanceId, cardId: valid.CardId, removeCardInstanceId: valid.RemoveCardInstanceId.GetValueOrDefault() + 999);
                });
                var res = sim.Run(new OfficialSimRequest { ClassId = "NEC", Seed = 2026, Scope = OfficialSimScope.UpToFloor, MaxFloor = 2, MemoryFileSystem = memFs }, tamperShopRemove);
                Assert.AreEqual(OfficialSimOutcome.IllegalCommand, res.Outcome, res.EndReason);
                Assert.AreEqual(1, res.IllegalCommandAttempts);
                Assert.AreEqual(writesAtTamper, memFs.WriteOperationCount, "거부된 상점 제거 명령은 저장을 변경하면 안 된다");
            }

            // 4. 정상 치명 확인 Key + 만료/변조 Generation (상점 치명 제거 확인 단계)
            {
                var (checkpoint, eventData, memFs) = OpenShopWithOneCardDeck(sim, gold: 100);
                var legalBefore = OfficialCommandEnumerator.EnumerateRun(checkpoint, Official, eventData, null, 0, out _, out _, out _, out _, out _);
                var remCmd = legalBefore.Single(c => c.Kind == OfficialSimCommandKind.ShopRemoveCard);
                IReadOnlyList<string> spCards = null;
                BattleContext spBattle = null;
                int lethalGen = 0;
                IReadOnlyList<string> evCards = null;
                var dummyResult = new OfficialSimResult();
                var remOut = sim.ExecuteRunCommand(checkpoint, eventData, remCmd, new OfficialSimRequest(), basePolicy, dummyResult, ref spCards, ref spBattle, ref lethalGen, ref evCards, out string sr, out _);
                Assert.AreEqual(OfficialSimOutcome.InProgress, remOut, sr);

                var legalConfirm = OfficialCommandEnumerator.EnumerateRun(checkpoint, Official, eventData, null, 0, out _, out _, out var shopSt, out _, out _);
                Assert.IsTrue(shopSt.HasPendingLethalRemoval);
                var validConfirm = legalConfirm.Single(c => c.Kind == OfficialSimCommandKind.ShopConfirmLethalRemove);
                var staleGenCmd = new OfficialSimCommand(
                    validConfirm.Kind,
                    validConfirm.Key,
                    removeCardInstanceId: validConfirm.RemoveCardInstanceId,
                    generation: validConfirm.Generation + 99);
                Assert.IsFalse(legalConfirm.Any(c => c.Equals(staleGenCmd)), "만료/변조 Generation은 권위 합법 목록과 일치하면 안 된다");
                Assert.IsTrue(legalConfirm.Any(c => c.Equals(validConfirm)));

                int writesBefore = memFs.WriteOperationCount;
                var runSnapBefore = OfficialStateComparer.CaptureRun(checkpoint.Run, checkpoint.Phase, OfficialSimOutcome.InProgress, "");
                // 유효 취소 경로 확인 (TryCancelShopRemoval 정상 반환 계약)
                var cancelCmd = legalConfirm.Single(c => c.Kind == OfficialSimCommandKind.ShopCancelLethalRemove);
                var cancelOut = sim.ExecuteRunCommand(checkpoint, eventData, cancelCmd, new OfficialSimRequest(), basePolicy, dummyResult, ref spCards, ref spBattle, ref lethalGen, ref evCards, out string cancelReason, out string cancelErr);
                Assert.AreEqual(OfficialSimOutcome.InProgress, cancelOut, cancelErr + ":" + cancelReason);
                Assert.AreEqual(writesBefore, memFs.WriteOperationCount, "상점 치명 제거 취소는 저장하지 않는다");
                Assert.AreEqual(1, checkpoint.Run.Deck.Count);
                Assert.AreEqual(100, checkpoint.Run.Gold);
                var runSnapAfter = OfficialStateComparer.CaptureRun(checkpoint.Run, checkpoint.Phase, OfficialSimOutcome.InProgress, "");
                Assert.IsFalse(OfficialStateComparer.CompareRun(runSnapBefore, runSnapAfter).IsEquivalent, "치명 대기 해제 차이가 감지되어야 한다");
            }
        }

        // ---------- PM-F06 (V02): 공통 정책 상태의 완전 읽기 전용 및 불변성 보장 (전체 8개 시험) ----------

        [Test]
        public void PM_F06_PolicyState_AllCollectionsNestedViewsAndLegalCommands_AreStrictlyImmutableAndIsolated()
        {
            // 1. 리플렉션 계약 검증: 정책 노출 타입 전체에 가변 public field, public setter, 가변 Core 객체 노출 0건
            Type[] exposedTypes =
            {
                typeof(OfficialSimState),
                typeof(OfficialSimBattleState),
                typeof(OfficialSimRewardState),
                typeof(OfficialSimShopState),
                typeof(OfficialSimShopOfferView),
                typeof(OfficialSimRestState),
                typeof(OfficialSimEventState),
                typeof(OfficialSimEventOptionView),
                typeof(OfficialSimCardView),
                typeof(OfficialSimHandCardView),
                typeof(OfficialSimSlotView),
                typeof(OfficialSimStatusView),
                typeof(OfficialSimTrapView),
                typeof(OfficialSimTrapEffectView),
                typeof(OfficialSimIntentView),
                typeof(OfficialSimBossInfoView),
                typeof(OfficialSimEvolutionView),
                typeof(OfficialSimCommand)
            };
            Type[] forbiddenCoreMutableTypes =
            {
                typeof(BattleContext),
                typeof(RunState),
                typeof(BattleRandom),
                typeof(HandCardView),
                typeof(SlotView),
                typeof(StatusView),
                typeof(InstalledTrapView),
                typeof(TrapEffectView),
                typeof(IntentView),
                typeof(BossInfoView),
                typeof(EvolutionView),
                typeof(OfficialEventOptionView),
                typeof(RuntimeCard),
                typeof(RuntimeUnit)
            };
            foreach (var t in exposedTypes)
            {
                var publicFields = t.GetFields(BindingFlags.Public | BindingFlags.Instance);
                Assert.IsEmpty(publicFields, $"{t.Name} must not expose public fields");
                foreach (var prop in t.GetProperties(BindingFlags.Public | BindingFlags.Instance))
                {
                    Assert.IsNull(prop.GetSetMethod(nonPublic: false), $"{t.Name}.{prop.Name} must not have a public setter");
                    Assert.IsFalse(forbiddenCoreMutableTypes.Contains(prop.PropertyType), $"{t.Name}.{prop.Name} must not expose mutable Core type {prop.PropertyType.Name}");
                    if (prop.PropertyType.IsGenericType)
                    {
                        foreach (var arg in prop.PropertyType.GetGenericArguments())
                            Assert.IsFalse(forbiddenCoreMutableTypes.Contains(arg), $"{t.Name}.{prop.Name} generic arg must not expose mutable Core type {arg.Name}");
                    }
                }
            }

            // 2. 원본 입력 배열·리스트 변경 후 스냅샷 불변 확인
            var deckArr = new[] { new OfficialSimCardView(1, "RD15_C_NEC_SM01") };
            var relicList = new List<string> { "RD17-S01" };
            var visitedList = new List<string> { "F1-N1" };
            var clearedArr = new[] { 1 };
            var rewardChoices = new List<string> { "RD15_C_NEC_SM01", "RD15_C_NEC_SK01" };
            var shopOffers = new List<OfficialSimShopOfferView> { new OfficialSimShopOfferView("O1", 0, OfficialShopItemKind.Card, "RD15_C_COM_SK01", 35, false) };
            var restBuffs = new List<string> { NodeBuffIds.AllyAtk };
            var restDebuffs = new List<int> { 1 };
            var evOpts = new List<OfficialSimEventOptionView> { new OfficialSimEventOptionView(1, true, null) };
            var evCards = new List<string> { "RD15_C_NEC_SM01" };
            var pickArr = new[] { "E1" };

            var rewardSt = new OfficialSimRewardState("F1-N1", 8, true, false, rewardChoices, null);
            var shopSt = new OfficialSimShopState("F2-N3", 0, false, false, 0, null, shopOffers);
            var restSt = new OfficialSimRestState("F1-N5", true, 24, restBuffs, restDebuffs, false);
            var evSt = new OfficialSimEventState("F1-N4", "EVT_CURSED_CHEST", 1, false, false, false, false, false, evOpts, evCards);
            var stateObj = new OfficialSimState(OfficialSimPhase.Map, "NEC", 2026, ExpectedOfficialFingerprint, 1, 1, "F1-N1", NodeKind.Battle, 80, 80, 0, RunOutcome.InProgress, deckArr, relicList, visitedList, clearedArr, null, rewardSt, shopSt, restSt, evSt);
            var cmdObj = new OfficialSimCommand(OfficialSimCommandKind.PlayCard, "k", 1, "RD15_C_NEC_SM01", CardInputType.Enemy, pickArr);

            // 원본 변경
            deckArr[0] = new OfficialSimCardView(99, "MUTATED");
            relicList.Add("MUTATED");
            visitedList.Clear();
            clearedArr[0] = 99;
            rewardChoices[0] = "MUTATED";
            shopOffers.Clear();
            restBuffs.Add("MUTATED");
            restDebuffs[0] = 999;
            evOpts.Clear();
            evCards.Add("MUTATED");
            pickArr[0] = "MUTATED";

            Assert.AreEqual("RD15_C_NEC_SM01", stateObj.Deck[0].CardId);
            Assert.AreEqual(1, stateObj.Relics.Count);
            Assert.AreEqual(1, stateObj.VisitedNodeIds.Count);
            Assert.AreEqual(1, stateObj.ClearedFloors[0]);
            Assert.AreEqual("RD15_C_NEC_SM01", rewardSt.CardChoices[0]);
            Assert.AreEqual(1, shopSt.Offers.Count);
            Assert.AreEqual(1, restSt.BuffCandidateIds.Count);
            Assert.AreEqual(1, restSt.PurifiableDebuffSequences[0]);
            Assert.AreEqual(1, evSt.Options.Count);
            Assert.AreEqual(1, evSt.CardChoices.Count);
            Assert.AreEqual("E1", cmdObj.PickKeys[0]);

            // 3. 정책 측 컬렉션 IList 캐스팅 및 변경 시도 -> 모두 NotSupportedException
            Assert.Throws<NotSupportedException>(() => ((IList<OfficialSimCardView>)stateObj.Deck)[0] = null);
            Assert.Throws<NotSupportedException>(() => ((IList<string>)stateObj.Relics).Add("X"));
            Assert.Throws<NotSupportedException>(() => ((IList<string>)stateObj.VisitedNodeIds).Clear());
            Assert.Throws<NotSupportedException>(() => ((IList<int>)stateObj.ClearedFloors)[0] = 5);
            Assert.Throws<NotSupportedException>(() => ((IList<string>)rewardSt.CardChoices)[0] = "X");
            Assert.Throws<NotSupportedException>(() => ((IList<OfficialSimShopOfferView>)shopSt.Offers).Clear());
            Assert.Throws<NotSupportedException>(() => ((IList<string>)restSt.BuffCandidateIds).Add("X"));
            Assert.Throws<NotSupportedException>(() => ((IList<int>)restSt.PurifiableDebuffSequences)[0] = 0);
            Assert.Throws<NotSupportedException>(() => ((IList<OfficialSimEventOptionView>)evSt.Options).Clear());
            Assert.Throws<NotSupportedException>(() => ((IList<string>)evSt.CardChoices).Add("X"));
            Assert.Throws<NotSupportedException>(() => ((IList<string>)cmdObj.PickKeys)[0] = "X");

            // 4. 전투 스냅샷·합법 명령 목록 불변성, 이전 스냅샷 독립성, 정책 조회 전후 Core 상태·RNG 무변경 확인
            var sim = new OfficialCoreSimulator(Official);
            var adapter = PrepareTwoAttackerBattle(sim, seed: 710);
            var coreBefore = adapter.CaptureBattleStateSnapshot();
            var rngBefore = adapter.Context.Random.CaptureState();

            var snap1 = adapter.CaptureState();
            var legal = adapter.GetLegalCommands();
            Assert.Throws<NotSupportedException>(() => ((IList<OfficialSimCommand>)legal).Clear());
            Assert.Throws<NotSupportedException>(() => ((IList<OfficialSimHandCardView>)snap1.Battle.Hand).Clear());
            Assert.Throws<NotSupportedException>(() => ((IList<OfficialSimSlotView>)snap1.Battle.Allies).Clear());
            Assert.Throws<NotSupportedException>(() => ((IList<OfficialSimSlotView>)snap1.Battle.Enemies).Clear());
            Assert.Throws<NotSupportedException>(() => ((IList<OfficialSimTrapView>)snap1.Battle.Traps).Clear());
            Assert.Throws<NotSupportedException>(() => ((IList<OfficialSimStatusView>)snap1.Battle.PlayerStatuses).Clear());

            // 조회 직후 Core 상태·RNG 변화 0
            Assert.IsTrue(OfficialStateComparer.CompareBattle(coreBefore, adapter.CaptureBattleStateSnapshot()).IsEquivalent);
            Assert.AreEqual(rngBefore, adapter.Context.Random.CaptureState());

            // 다음 상태 진행 후 이전 스냅샷(snap1) 독립성 확인
            int turn1 = snap1.Battle.Turn;
            int crystal1 = snap1.Battle.Crystal;
            int handCount1 = snap1.Battle.Hand.Count;
            var endTurn = legal.Single(c => c.Kind == OfficialSimCommandKind.EndTurn);
            adapter.TryExecute(endTurn, legal, out _);
            var snap2 = adapter.CaptureState();
            Assert.AreEqual(turn1, snap1.Battle.Turn);
            Assert.AreEqual(crystal1, snap1.Battle.Crystal);
            Assert.AreEqual(handCount1, snap1.Battle.Hand.Count);
            Assert.Greater(snap2.Battle.Turn, snap1.Battle.Turn);
        }

        // ---------- PM-F07 (V05 / V06): 결정적 상태 비교 및 재현성 검증 ----------

        [Test]
        public void PM_F07_DeterministicBattleStateComparer_DetectsAllGameplayRelevantDifferences()
        {
            var sim = new OfficialCoreSimulator(Official);
            OfficialBattleSessionAdapter OpenPair() => PrepareTwoAttackerBattle(sim, seed: 800);

            // 기준 동등성 확인
            var baseA = OpenPair();
            var baseB = OpenPair();
            var eq = OfficialStateComparer.CompareBattle(baseA.CaptureBattleStateSnapshot(), baseB.CaptureBattleStateSnapshot());
            Assert.IsTrue(eq.IsEquivalent, string.Join("; ", eq.Differences));
            Assert.AreEqual(eq.SummaryHashA, eq.SummaryHashB);

            void AssertDetectsDiff(string label, Action<OfficialBattleSessionAdapter> mutate, string expectedSectionPrefix)
            {
                var a = OpenPair();
                var b = OpenPair();
                mutate(b);
                var cmp = OfficialStateComparer.CompareBattle(a.CaptureBattleStateSnapshot(), b.CaptureBattleStateSnapshot());
                Assert.IsFalse(cmp.IsEquivalent, $"[{label}] state difference must be detected");
                Assert.IsTrue(cmp.Differences.Any(d => d.StartsWith(expectedSectionPrefix, StringComparison.Ordinal)),
                    $"[{label}] expected section '{expectedSectionPrefix}' in [{string.Join(" | ", cmp.Differences)}]");
                Assert.AreNotEqual(cmp.SummaryHashA, cmp.SummaryHashB, $"[{label}] summary hash must also differ");
            }

            // 1. Shield 차이
            AssertDetectsDiff("ShieldDiff", b => b.Context.Player.Statuses.Apply(StatusType.Shield, 5, b.Context), "PlayerUnit");

            // 2. 공격력(ATK 수정자) 차이
            AssertDetectsDiff("AttackDiff", b => b.Context.Allies[0].Attack.AdditiveModifier += 2, "Allies");

            // 3. 상태 지속 정보 차이 (Weak 1턴 vs Weak 2턴)
            {
                var a = OpenPair();
                var b = OpenPair();
                a.Context.Enemies[0].Statuses.Apply(StatusType.Weak, 1, a.Context);
                b.Context.Enemies[0].Statuses.Apply(StatusType.Weak, 2, b.Context);
                var cmp = OfficialStateComparer.CompareBattle(a.CaptureBattleStateSnapshot(), b.CaptureBattleStateSnapshot());
                Assert.IsFalse(cmp.IsEquivalent);
                Assert.IsTrue(cmp.Differences.Any(d => d.StartsWith("Enemies", StringComparison.Ordinal)));
            }

            // 4. 카드 순서 차이 (손패 및 드로우 더미 동일 구성, 순서만 다름)
            AssertDetectsDiff("HandOrderDiff", b =>
            {
                var handField = typeof(RuntimeDeck).GetField("_hand", BindingFlags.Instance | BindingFlags.NonPublic);
                var list = (List<RuntimeCard>)handField.GetValue(b.Context.Player.Deck);
                Assert.GreaterOrEqual(list.Count, 2);
                var tmp = list[0];
                list[0] = list[1];
                list[1] = tmp;
            }, "Deck.Hand");
            {
                var a = sim.OpenBattle(new OfficialBattleSimRequest { ClassId = "NEC", EncounterId = "ENC.F1.N1", RunSeed = 802, BattleSeed = 802 });
                var b = sim.OpenBattle(new OfficialBattleSimRequest { ClassId = "NEC", EncounterId = "ENC.F1.N1", RunSeed = 802, BattleSeed = 802 });
                var drawField = typeof(RuntimeDeck).GetField("_draw", BindingFlags.Instance | BindingFlags.NonPublic);
                var list = (List<RuntimeCard>)drawField.GetValue(b.Context.Player.Deck);
                Assert.GreaterOrEqual(list.Count, 2);
                var tmp = list[0];
                list[0] = list[1];
                list[1] = tmp;
                var cmp = OfficialStateComparer.CompareBattle(a.CaptureBattleStateSnapshot(), b.CaptureBattleStateSnapshot());
                Assert.IsFalse(cmp.IsEquivalent, "드로우 더미 순서 차이를 검출해야 한다");
                Assert.IsTrue(cmp.Differences.Any(d => d.StartsWith("Deck.Draw", StringComparison.Ordinal)));
            }

            // 5. 카드 런타임 상태 차이 (CombatCostDiscount / Cost)
            AssertDetectsDiff("CardRuntimeCostDiff", b =>
            {
                Assert.IsNotEmpty(b.Context.Player.Deck.Hand);
                b.Context.Player.Deck.Hand[0].Cost += 1;
            }, "Deck.Hand");

            // 6. 함정 상태 차이
            AssertDetectsDiff("TrapStateDiff", b => GiveAndPlay(b, "RD15_C_COM_TR03"), "Traps");

            // 7. 선택 대기 상태 차이
            AssertDetectsDiff("ChoicePendingDiff", b =>
            {
                b.Context.ExecuteJudgment(new JudgmentInputRecord("TestDiffChoice"), ctx =>
                {
                    Assert.IsTrue(ctx.RequestChoice<int>(_ => true, (_, __) => { }));
                }, JudgmentInputKind.Player);
            }, "Choice");

            // 8. 적 대기열 실제 구성 차이 (개수 동일, 적 대기열 내부 DataId만 다름!)
            {
                string reserveEncounterId = Official.MapSlots
                    .Where(s => !string.IsNullOrEmpty(s.EncounterId))
                    .Select(s => s.EncounterId)
                    .Distinct(StringComparer.Ordinal)
                    .OrderBy(id => id, StringComparer.Ordinal)
                    .First(id => sim.OpenBattle(new OfficialBattleSimRequest { ClassId = "NEC", EncounterId = id, RunSeed = 801, BattleSeed = 801 }).Context.EnemyReserveQueueCount > 0);
                var a = sim.OpenBattle(new OfficialBattleSimRequest { ClassId = "NEC", EncounterId = reserveEncounterId, RunSeed = 801, BattleSeed = 801 });
                var b = sim.OpenBattle(new OfficialBattleSimRequest { ClassId = "NEC", EncounterId = reserveEncounterId, RunSeed = 801, BattleSeed = 801 });
                Assert.Greater(a.Context.EnemyReserveQueueCount, 0);
                Assert.AreEqual(a.Context.EnemyReserveQueueCount, b.Context.EnemyReserveQueueCount);
                var qField = typeof(BattleContext).GetField("_enemyReserveQueue", BindingFlags.Instance | BindingFlags.NonPublic);
                var qB = (Queue<RuntimeEnemy>)qField.GetValue(b.Context);
                var firstReserve = qB.Peek();
                firstReserve.ChangeDefinition("ENM_DIFF_RESERVE", firstReserve.MaxHP.BaseValue, firstReserve.Attack.BaseValue, firstReserve.Defense.BaseValue);
                Assert.AreEqual(a.Context.EnemyReserveQueueCount, b.Context.EnemyReserveQueueCount, "개수는 동일해야 구성 차이 검출력을 입증한다");
                var cmp = OfficialStateComparer.CompareBattle(a.CaptureBattleStateSnapshot(), b.CaptureBattleStateSnapshot());
                Assert.IsFalse(cmp.IsEquivalent, "동일 개수라도 적 대기열 DataId 구성 차이를 검출해야 한다");
                Assert.IsTrue(cmp.Differences.Any(d => d.StartsWith("EnemyReserves", StringComparison.Ordinal)));
            }

            // 9. RNG 상태 차이
            AssertDetectsDiff("RngStateDiff", b => b.Context.Random.NextUInt(), "Rng");

            // 10. NextTurnCrystal 차이
            AssertDetectsDiff("NextTurnCrystalDiff", b => b.Context.Player.NextTurnCrystal += 1, "PlayerResources");
        }

        [Test]
        public void PM_F07_DeterministicRunStateComparer_DetectsRunBuffDebuffAndNonBattleSessionDifferences()
        {
            var sim = new OfficialCoreSimulator(Official);
            (OfficialRunCheckpointSession ck, GameDataLoadResult ev) StartRun(long seed)
            {
                var fs = new SimMemoryFileSystem();
                var store = new OfficialRunCheckpointStore("mem://cmp", fs);
                var ev = new GameDataLoadResult();
                var profile = RunStartProfile.FromMeta(MetaSaveDTO.New());
                Assert.AreEqual(OfficialCheckpointStatus.Ok, OfficialRunCheckpointSession.TryStartNew(store, Official, "SIM-CMP-" + seed, seed, "NEC", profile, out var ck, ev));
                return (ck, ev);
            }

            // 1. 런 노드 버프 차이
            {
                var (a, _) = StartRun(901);
                var (b, _) = StartRun(901);
                Assert.IsTrue(OfficialStateComparer.CompareRun(
                    OfficialStateComparer.CaptureRun(a.Run, a.Phase, OfficialSimOutcome.InProgress, ""),
                    OfficialStateComparer.CaptureRun(b.Run, b.Phase, OfficialSimOutcome.InProgress, "")).IsEquivalent);

                var rng = new BattleRandom(1);
                Assert.IsTrue(RunPersistentEffects.TryAcquireNodeBuff(b.Run, NodeBuffIds.AllyAtk, rng, out _, out _));
                var cmp = OfficialStateComparer.CompareRun(
                    OfficialStateComparer.CaptureRun(a.Run, a.Phase, OfficialSimOutcome.InProgress, ""),
                    OfficialStateComparer.CaptureRun(b.Run, b.Phase, OfficialSimOutcome.InProgress, ""));
                Assert.IsFalse(cmp.IsEquivalent, "런 노드 버프 차이를 검출해야 한다");
            }

            // 2. 런 층 디버프 차이
            {
                var (a, _) = StartRun(902);
                var (b, _) = StartRun(902);
                Assert.IsTrue(RunPersistentEffects.TryAcquireFloorDebuffFromEvent(b.Run, "DEBUFF_TEST_01", "TEST_DEBUFF", out _, out _));
                var cmp = OfficialStateComparer.CompareRun(
                    OfficialStateComparer.CaptureRun(a.Run, a.Phase, OfficialSimOutcome.InProgress, ""),
                    OfficialStateComparer.CaptureRun(b.Run, b.Phase, OfficialSimOutcome.InProgress, ""));
                Assert.IsFalse(cmp.IsEquivalent, "런 층 디버프 차이를 검출해야 한다");
            }

            // 3. 비전투 세션 진행 상태 차이 (상점 치명 제거 대기 / 이벤트 대기 세대)
            {
                var (a, _) = StartRun(903);
                var (b, _) = StartRun(903);
                var cmp = OfficialStateComparer.CompareRun(
                    OfficialStateComparer.CaptureRun(a.Run, a.Phase, OfficialSimOutcome.InProgress, "", pendingEventLethalGeneration: 0),
                    OfficialStateComparer.CaptureRun(b.Run, b.Phase, OfficialSimOutcome.InProgress, "", pendingEventLethalGeneration: 2));
                Assert.IsFalse(cmp.IsEquivalent, "비전투 세션 치명 확인 대기 상태 차이를 검출해야 한다");
                Assert.IsTrue(cmp.Differences.Any(d => d.StartsWith("PendingEventLethalGen", StringComparison.Ordinal)));
            }
        }

        // ---------- EXEC-03 F07-A~D 집중 부정 시험 (V01~V04) ----------

        private sealed class InspectionTestSubject
        {
            private readonly int _intVal;
            private readonly string _strVal;
            private readonly List<string> _listVal;
            private readonly string _nullableRef;

            public InspectionTestSubject(int intVal, string strVal, List<string> listVal, string nullableRef)
            {
                _intVal = intVal;
                _strVal = strVal;
                _listVal = listVal;
                _nullableRef = nullableRef;
            }
        }

        [Test]
        public void PM_F07A_RequiredFieldInspection_FailsClosedOnMissingTypeMismatchAndUnexpectedNull_NeverMasksAsDefault()
        {
            // 1. 정상 비기본값 조회 성공
            var populated = new InspectionTestSubject(7, "hello", new List<string> { "x" }, "opt");
            Assert.AreEqual(7, OfficialStateComparer.ReadRequiredField<int>(populated, "_intVal"));
            Assert.AreEqual("hello", OfficialStateComparer.ReadRequiredField<string>(populated, "_strVal"));
            Assert.AreEqual(1, OfficialStateComparer.ReadRequiredField<List<string>>(populated, "_listVal").Count);
            Assert.AreEqual("opt", OfficialStateComparer.ReadRequiredField<string>(populated, "_nullableRef", allowNullValue: true));

            // 2. 실제 정상 0, 빈 컬렉션, 정상 허용 null 처리 (오거부 0건)
            var defaults = new InspectionTestSubject(0, "", new List<string>(), null);
            Assert.AreEqual(0, OfficialStateComparer.ReadRequiredField<int>(defaults, "_intVal"));
            Assert.IsEmpty(OfficialStateComparer.ReadRequiredField<List<string>>(defaults, "_listVal"));
            Assert.IsNull(OfficialStateComparer.ReadRequiredField<string>(defaults, "_nullableRef", allowNullValue: true));

            // 실제 Core에서 활성 전투 중 OfficialRelics는 비-null로 실제 플래그가 조회되고, CloseSession() 후에는 정상 null 허용으로 오류 없이 캡처된다.
            var sim = new OfficialCoreSimulator(Official);
            var activeRelicA = sim.OpenBattle(new OfficialBattleSimRequest { ClassId = "NEC", EncounterId = "ENC.F1.N1", RunSeed = 910, BattleSeed = 910 });
            var activeRelicB = sim.OpenBattle(new OfficialBattleSimRequest { ClassId = "NEC", EncounterId = "ENC.F1.N1", RunSeed = 910, BattleSeed = 910 });
            Assert.IsNotNull(activeRelicA.Context.OfficialRelics);
            Assert.That(activeRelicA.CaptureBattleStateSnapshot().CanonicalText, Does.Not.Contain("State=NULL"));
            activeRelicB.Context.OfficialRelics.S01Used = true;
            var relicDiff = OfficialStateComparer.CompareBattle(activeRelicA.CaptureBattleStateSnapshot(), activeRelicB.CaptureBattleStateSnapshot());
            Assert.IsFalse(relicDiff.IsEquivalent, "활성 전투 OfficialRelics.S01Used 상태 차이를 실제 검출해야 한다");
            Assert.IsTrue(relicDiff.Differences.Any(d => d.StartsWith("Relics:", StringComparison.Ordinal)));

            activeRelicA.Context.CloseSession();
            var closedSnap = activeRelicA.CaptureBattleStateSnapshot();
            Assert.IsTrue(closedSnap.IsComparable);
            Assert.That(closedSnap.CanonicalText, Does.Contain("State=NULL"));

            // 3. 존재하지 않는 필수 필드 조회 실패 (기본값 0/false/null로 은폐 금지)
            var missingEx = Assert.Throws<OfficialStateInspectionException>(() =>
                OfficialStateComparer.ReadRequiredField<int>(defaults, "_doesNotExist"));
            Assert.AreEqual(OfficialStateInspectionErrorKind.MissingField, missingEx.ErrorKind);

            // 4. 필수 필드 타입 불일치
            var mismatchEx1 = Assert.Throws<OfficialStateInspectionException>(() =>
                OfficialStateComparer.ReadRequiredField<string>(populated, "_intVal"));
            Assert.AreEqual(OfficialStateInspectionErrorKind.TypeMismatch, mismatchEx1.ErrorKind);
            var mismatchEx2 = Assert.Throws<OfficialStateInspectionException>(() =>
                OfficialStateComparer.ReadRequiredField<int>(populated, "_strVal"));
            Assert.AreEqual(OfficialStateInspectionErrorKind.TypeMismatch, mismatchEx2.ErrorKind);

            // 5. 정상 null 비허용 필수 필드가 null일 때 실패
            var nullEx = Assert.Throws<OfficialStateInspectionException>(() =>
                OfficialStateComparer.ReadRequiredField<List<string>>(new InspectionTestSubject(0, "a", null, null), "_listVal", allowNullValue: false));
            Assert.AreEqual(OfficialStateInspectionErrorKind.UnexpectedNull, nullEx.ErrorKind);

            // 6. 조회 실패 상태와 정상 기본값 상태의 구분 + 실패 상태끼리도 동등성 PASS 절대 금지
            var normalAdapter = sim.OpenBattle(new OfficialBattleSimRequest { ClassId = "NEC", EncounterId = "ENC.F1.N1", RunSeed = 911, BattleSeed = 911 });
            var normalSnap = normalAdapter.CaptureBattleStateSnapshot();
            var failedSnap1 = OfficialBattleStateSnapshot.CreateUncomparableFailure("MISSING_FIELD", "StatusContainer._normalShield");
            var failedSnap2 = OfficialBattleStateSnapshot.CreateUncomparableFailure("MISSING_FIELD", "StatusContainer._normalShield");

            var failVsNormal = OfficialStateComparer.CompareBattle(failedSnap1, normalSnap);
            Assert.IsFalse(failVsNormal.IsComparable);
            Assert.IsFalse(failVsNormal.IsEquivalent, "조회 실패 상태는 정상 기본값 상태와 동등 PASS로 처리될 수 없다");
            Assert.IsTrue(failVsNormal.Differences.Any(d => d.StartsWith("UncomparableStateA:", StringComparison.Ordinal)));

            var failVsFail = OfficialStateComparer.CompareBattle(failedSnap1, failedSnap2);
            Assert.IsFalse(failVsFail.IsComparable);
            Assert.IsFalse(failVsFail.IsEquivalent, "두 스냅샷이 모두 조회 실패여도 동등 PASS로 처리될 수 없다");
        }

        [Test]
        public void PM_F07B_ActiveChoiceAndFieldReservations_CompareWaitingDiscardCandidates_BlockGenericChoiceFalsePass_AndDetectReservationKindDiff()
        {
            var sim = new OfficialCoreSimulator(Official);

            // 1. 공식 WaitingDiscard: 동일 후보/대기 수일 때 비교 가능·동등 PASS, 후보 또는 PendingDiscards가 다르면 즉시 불일치 검출
            {
                var a = sim.OpenBattle(new OfficialBattleSimRequest { ClassId = "NEC", EncounterId = "ENC.F1.N1", RunSeed = 920, BattleSeed = 920 });
                var b = sim.OpenBattle(new OfficialBattleSimRequest { ClassId = "NEC", EncounterId = "ENC.F1.N1", RunSeed = 920, BattleSeed = 920 });
                a.Context.ExecuteJudgment(new JudgmentInputRecord("DiscardA"), ctx => ctx.RequestDiscard(1), JudgmentInputKind.Player);
                b.Context.ExecuteJudgment(new JudgmentInputRecord("DiscardB"), ctx => ctx.RequestDiscard(1), JudgmentInputKind.Player);

                var snapA = a.CaptureBattleStateSnapshot();
                var snapB = b.CaptureBattleStateSnapshot();
                Assert.IsTrue(snapA.IsComparable);
                Assert.IsTrue(snapB.IsComparable);
                Assert.That(snapA.CanonicalText, Does.Contain("Kind=WaitingDiscard"));
                Assert.That(snapA.CanonicalText, Does.Contain("Candidates=["));
                var eq = OfficialStateComparer.CompareBattle(snapA, snapB);
                Assert.IsTrue(eq.IsEquivalent, string.Join("; ", eq.Differences));

                // PendingDiscards가 다른 WaitingDiscard(1장 vs 2장) 차이 검출
                var c = sim.OpenBattle(new OfficialBattleSimRequest { ClassId = "NEC", EncounterId = "ENC.F1.N1", RunSeed = 920, BattleSeed = 920 });
                c.Context.ExecuteJudgment(new JudgmentInputRecord("DiscardC"), ctx => ctx.RequestDiscard(2), JudgmentInputKind.Player);
                var diffDiscard = OfficialStateComparer.CompareBattle(snapA, c.CaptureBattleStateSnapshot());
                Assert.IsTrue(diffDiscard.IsComparable);
                Assert.IsFalse(diffDiscard.IsEquivalent);
                Assert.IsTrue(diffDiscard.Differences.Any(d => d.StartsWith("Choice:", StringComparison.Ordinal)));
            }

            // 2. 비-WaitingDiscard 일반 BattleChoiceRequest<T>: 서로 다른 검증/실행 의미를 가진 두 선택이 거짓 PASS 되지 않도록 비교 불가 차단
            {
                var a = PrepareTwoAttackerBattle(sim, seed: 921);
                var b = PrepareTwoAttackerBattle(sim, seed: 921);
                a.Context.ExecuteJudgment(new JudgmentInputRecord("GenericA"), ctx =>
                    Assert.IsTrue(ctx.RequestChoice<int>(x => x > 0, (c, v) => c.Player.CurrentCrystal += v)), JudgmentInputKind.Player);
                b.Context.ExecuteJudgment(new JudgmentInputRecord("GenericB"), ctx =>
                    Assert.IsTrue(ctx.RequestChoice<int>(x => x < 0, (c, v) => c.Player.CurrentCrystal -= v)), JudgmentInputKind.Player);

                var snapA = a.CaptureBattleStateSnapshot();
                var snapB = b.CaptureBattleStateSnapshot();
                Assert.IsFalse(snapA.IsComparable);
                Assert.IsFalse(snapB.IsComparable);
                Assert.That(snapA.UncomparableReason, Does.Contain("UNCOMPARABLE_GENERIC_ACTIVE_CHOICE"));
                var cmp = OfficialStateComparer.CompareBattle(snapA, snapB);
                Assert.IsFalse(cmp.IsComparable);
                Assert.IsFalse(cmp.IsEquivalent, "일반 BattleChoiceRequest<T> 델리게이트 의미 차이는 거짓 동등 PASS가 될 수 없다");
            }

            // 3. 아군 슬롯 예약 종류(Kind)·소유자 차이 및 적 슬롯 예약 순서 차이 검출
            {
                var a = sim.OpenBattle(new OfficialBattleSimRequest { ClassId = "NEC", EncounterId = "ENC.F1.N1", RunSeed = 922, BattleSeed = 922 });
                var b = sim.OpenBattle(new OfficialBattleSimRequest { ClassId = "NEC", EncounterId = "ENC.F1.N1", RunSeed = 922, BattleSeed = 922 });
                Assert.IsTrue(a.Context.Field.TryReserveAllySlot(a.Context, SlotPosition.Front, AllyReservationKind.NormalSummon, new object(), out _));
                Assert.IsTrue(b.Context.Field.TryReserveAllySlot(b.Context, SlotPosition.Front, AllyReservationKind.Revive, new object(), out _));
                var cmpAlly = OfficialStateComparer.CompareBattle(a.CaptureBattleStateSnapshot(), b.CaptureBattleStateSnapshot());
                Assert.IsFalse(cmpAlly.IsEquivalent, "동일 슬롯이라도 아군 예약 Kind(NormalSummon vs Revive) 차이를 검출해야 한다");
                Assert.IsTrue(cmpAlly.Differences.Any(d => d.StartsWith("FieldReservations:", StringComparison.Ordinal)));

                var c = sim.OpenBattle(new OfficialBattleSimRequest { ClassId = "NEC", EncounterId = "ENC.F1.N1", RunSeed = 923, BattleSeed = 923 });
                var d = sim.OpenBattle(new OfficialBattleSimRequest { ClassId = "NEC", EncounterId = "ENC.F1.N1", RunSeed = 923, BattleSeed = 923 });
                // 빈 적 슬롯 두 개를 서로 다른 해제 순서로 예약
                var freeSlots = Enum.GetValues(typeof(SlotPosition)).Cast<SlotPosition>()
                    .Where(pos => c.Context.Field.At(TeamType.Enemy, pos) == null)
                    .Take(2)
                    .ToArray();
                Assert.AreEqual(2, freeSlots.Length);
                Assert.IsTrue(c.Context.Field.TryReserveEnemySlot(freeSlots[0]));
                Assert.IsTrue(c.Context.Field.TryReserveEnemySlot(freeSlots[1]));
                Assert.IsTrue(d.Context.Field.TryReserveEnemySlot(freeSlots[1]));
                Assert.IsTrue(d.Context.Field.TryReserveEnemySlot(freeSlots[0]));
                var cmpEnemyOrder = OfficialStateComparer.CompareBattle(c.CaptureBattleStateSnapshot(), d.CaptureBattleStateSnapshot());
                Assert.IsFalse(cmpEnemyOrder.IsEquivalent, "적 예약 슬롯의 해제 순서 차이를 검출해야 한다");
                Assert.IsTrue(cmpEnemyOrder.Differences.Any(x => x.StartsWith("FieldReservations:", StringComparison.Ordinal)));
            }
        }

        [Test]
        public void PM_F07C_ExecutionQueueBoundary_EnforcesEmptyQueueAtStableBoundaries_AndBlocksPendingActionFalsePass()
        {
            var sim = new OfficialCoreSimulator(Official);

            // 1. 정상 안정 경계(전투 시작·명령 실행·자동 공격·비상 중단)에서는 실행 대기열이 항상 비어 있고 비교 가능하다.
            var normal = PrepareTwoAttackerBattle(sim, seed: 930);
            Assert.IsFalse(normal.Context.Queue.HasPendingActions);
            Assert.IsTrue(normal.CaptureBattleStateSnapshot().IsComparable);
            normal.RunAutoAttackAll();
            Assert.IsFalse(normal.Context.Queue.HasPendingActions);
            Assert.IsTrue(normal.CaptureBattleStateSnapshot().IsComparable);

            var emergency = PrepareTwoAttackerBattle(sim, seed: 930);
            TriggerCoreEmergencyStop(emergency.Context);
            Assert.IsFalse(emergency.Context.Queue.HasPendingActions, "EmergencyCleanup은 대기 큐를 모두 비운다");
            var emSnap = emergency.CaptureBattleStateSnapshot();
            Assert.IsTrue(emSnap.IsComparable);
            Assert.IsFalse(OfficialStateComparer.CompareBattle(normal.CaptureBattleStateSnapshot(), emSnap).IsEquivalent, "비상 중단 상태와 정상 상태를 혼동하면 안 된다");

            // 2. 경계 위반(미실행 액션이 큐에 남은 상태): 서로 다른 액션이 대기 중일 때 거짓 동등 PASS 차단
            var pendingA = sim.OpenBattle(new OfficialBattleSimRequest { ClassId = "NEC", EncounterId = "ENC.F1.N1", RunSeed = 931, BattleSeed = 931 });
            var pendingB = sim.OpenBattle(new OfficialBattleSimRequest { ClassId = "NEC", EncounterId = "ENC.F1.N1", RunSeed = 931, BattleSeed = 931 });
            pendingA.Context.Queue.EnqueueMain(new EffectAction(BattleActionType.Trigger, "PendingA", c => c.Player.CurrentCrystal += 1));
            pendingB.Context.Queue.EnqueueMain(new EffectAction(BattleActionType.Trigger, "PendingB", c => c.Player.CurrentCrystal += 5));
            Assert.IsTrue(pendingA.Context.Queue.HasPendingActions);
            Assert.IsTrue(pendingB.Context.Queue.HasPendingActions);

            var snapA = pendingA.CaptureBattleStateSnapshot();
            var snapB = pendingB.CaptureBattleStateSnapshot();
            Assert.IsFalse(snapA.IsComparable);
            Assert.IsFalse(snapB.IsComparable);
            Assert.That(snapA.UncomparableReason, Does.Contain("UNSTABLE_BOUNDARY_PENDING_QUEUE_ACTIONS"));

            var cmp = OfficialStateComparer.CompareBattle(snapA, snapB);
            Assert.IsFalse(cmp.IsComparable);
            Assert.IsFalse(cmp.IsEquivalent, "실행 대기 액션이 남은 비안정 상태는 절대 동등 PASS로 처리될 수 없다");
        }

        [Test]
        public void PM_F07D_EnemyReservesAndPendingWaves_DetectFullUnitStateAndFifoOrderDifferences()
        {
            var sim = new OfficialCoreSimulator(Official);
            string reserveEncounterId = Official.MapSlots
                .Where(s => !string.IsNullOrEmpty(s.EncounterId))
                .Select(s => s.EncounterId)
                .Distinct(StringComparer.Ordinal)
                .OrderBy(id => id, StringComparer.Ordinal)
                .First(id => sim.OpenBattle(new OfficialBattleSimRequest { ClassId = "NEC", EncounterId = id, RunSeed = 940, BattleSeed = 940 }).Context.EnemyReserveQueueCount >= 2);

            var qField = typeof(BattleContext).GetField("_enemyReserveQueue", BindingFlags.Instance | BindingFlags.NonPublic);
            var wField = typeof(BattleContext).GetField("_pendingWaves", BindingFlags.Instance | BindingFlags.NonPublic);

            // 1. 적 대기열 개체의 동일 DataId·HP·MaxHP·ATK·DEF 하에서 상태이상·플래그·태그 차이 검출
            {
                var a = sim.OpenBattle(new OfficialBattleSimRequest { ClassId = "NEC", EncounterId = reserveEncounterId, RunSeed = 940, BattleSeed = 940 });
                var b = sim.OpenBattle(new OfficialBattleSimRequest { ClassId = "NEC", EncounterId = reserveEncounterId, RunSeed = 940, BattleSeed = 940 });
                var qB = (Queue<RuntimeEnemy>)qField.GetValue(b.Context);
                var firstB = qB.Peek();
                firstB.Statuses.Apply(StatusType.Weak, 2, b.Context);
                var cmpStatus = OfficialStateComparer.CompareBattle(a.CaptureBattleStateSnapshot(), b.CaptureBattleStateSnapshot());
                Assert.IsFalse(cmpStatus.IsEquivalent, "적 대기열 개체의 상태이상(Weak) 차이를 검출해야 한다");
                Assert.IsTrue(cmpStatus.Differences.Any(d => d.StartsWith("EnemyReserves:", StringComparison.Ordinal)));

                var c = sim.OpenBattle(new OfficialBattleSimRequest { ClassId = "NEC", EncounterId = reserveEncounterId, RunSeed = 940, BattleSeed = 940 });
                var qC = (Queue<RuntimeEnemy>)qField.GetValue(c.Context);
                qC.Peek().Flags.Untargetable = true;
                var cmpFlag = OfficialStateComparer.CompareBattle(a.CaptureBattleStateSnapshot(), c.CaptureBattleStateSnapshot());
                Assert.IsFalse(cmpFlag.IsEquivalent, "적 대기열 개체의 플래그(Untargetable) 차이를 검출해야 한다");
                Assert.IsTrue(cmpFlag.Differences.Any(d => d.StartsWith("EnemyReserves:", StringComparison.Ordinal)));
            }

            // 2. 적 대기열 FIFO 순서 차이 검출 (동일 개체 집합, 순서만 반전)
            {
                var a = sim.OpenBattle(new OfficialBattleSimRequest { ClassId = "NEC", EncounterId = reserveEncounterId, RunSeed = 941, BattleSeed = 941 });
                var b = sim.OpenBattle(new OfficialBattleSimRequest { ClassId = "NEC", EncounterId = reserveEncounterId, RunSeed = 941, BattleSeed = 941 });
                var qB = (Queue<RuntimeEnemy>)qField.GetValue(b.Context);
                var items = qB.ToArray();
                Assert.GreaterOrEqual(items.Length, 2);
                qB.Clear();
                // 앞 두 개체 순서 반전
                qB.Enqueue(items[1]);
                qB.Enqueue(items[0]);
                for (int i = 2; i < items.Length; i++) qB.Enqueue(items[i]);

                var cmpOrder = OfficialStateComparer.CompareBattle(a.CaptureBattleStateSnapshot(), b.CaptureBattleStateSnapshot());
                Assert.IsFalse(cmpOrder.IsEquivalent, "적 대기열 FIFO 순서 차이를 검출해야 한다");
                Assert.IsTrue(cmpOrder.Differences.Any(d => d.StartsWith("EnemyReserves:", StringComparison.Ordinal)));
            }

            // 3. 적 대기 웨이브(_pendingWaves)의 Defense·상태이상·순서 차이 검출
            {
                var a = sim.OpenBattle(new OfficialBattleSimRequest { ClassId = "NEC", EncounterId = "ENC.F1.N1", RunSeed = 942, BattleSeed = 942 });
                var b = sim.OpenBattle(new OfficialBattleSimRequest { ClassId = "NEC", EncounterId = "ENC.F1.N1", RunSeed = 942, BattleSeed = 942 });
                var wA = (List<RuntimeEnemy[]>)wField.GetValue(a.Context);
                var wB = (List<RuntimeEnemy[]>)wField.GetValue(b.Context);
                var eA = new RuntimeEnemy("W1", "ENM_W", 20, 5, 1, isBoss: false);
                var eB = new RuntimeEnemy("W1", "ENM_W", 20, 5, 3, isBoss: false); // 동일 UnitId/DataId/HP/ATK, DEF만 다름
                wA.Add(new[] { eA });
                wB.Add(new[] { eB });
                var cmpWaveDef = OfficialStateComparer.CompareBattle(a.CaptureBattleStateSnapshot(), b.CaptureBattleStateSnapshot());
                Assert.IsFalse(cmpWaveDef.IsEquivalent, "대기 웨이브 적의 Defense 차이를 검출해야 한다");
                Assert.IsTrue(cmpWaveDef.Differences.Any(d => d.StartsWith("EnemyReserves:", StringComparison.Ordinal)));
            }
        }

        [TestCase("NEC")]
        [TestCase("ELE")]
        [TestCase("BEA")]
        [TestCase("HOL")]
        public void V07_V08_T05_SameInputs_ProduceBitIdenticalResultsAcrossRepeatsAndInterleaving(string classId)
        {
            var simA = new OfficialCoreSimulator(Official);
            var simB = new OfficialCoreSimulator(Official);
            long[] seeds = { 101L, 2026L, 4096L };

            foreach (long seed in seeds)
            {
                var req = new OfficialSimRequest
                {
                    ClassId = classId,
                    Seed = seed,
                    Scope = OfficialSimScope.UpToFloor,
                    MaxFloor = 1
                };
                var first = simA.Run(req, new MinimalOfficialTestPolicy());
                // 실행 간 잔여 상태 오염 여부 확인을 위해 다른 클래스·시드 실행을 사이에 끼운다.
                simA.Run(new OfficialSimRequest
                {
                    ClassId = classId == "NEC" ? "HOL" : "NEC",
                    Seed = seed + 7777,
                    Scope = OfficialSimScope.SingleBattle,
                    MaxFloor = 1
                }, new MinimalOfficialTestPolicy());
                var second = simA.Run(req, new MinimalOfficialTestPolicy());
                var third = simB.Run(req, new MinimalOfficialTestPolicy());

                Assert.AreEqual(first.Outcome, second.Outcome, $"{classId} seed={seed} repeat outcome");
                Assert.AreEqual(first.EndReason, second.EndReason);
                Assert.AreEqual(first.ErrorCode, second.ErrorCode);

                // PM-F07: 요약 해시뿐 아니라 전체 공식 Run v4 스냅샷 구조 동등성까지 직접 비교
                var cmp12 = OfficialStateComparer.CompareRun(first.FinalRunSnapshot, second.FinalRunSnapshot);
                var cmp13 = OfficialStateComparer.CompareRun(first.FinalRunSnapshot, third.FinalRunSnapshot);
                Assert.IsTrue(cmp12.IsEquivalent, $"{classId} seed={seed} 1vs2: {string.Join("; ", cmp12.Differences)}");
                Assert.IsTrue(cmp13.IsEquivalent, $"{classId} seed={seed} 1vs3: {string.Join("; ", cmp13.Differences)}");
                Assert.AreEqual(first.FinalStateHash, second.FinalStateHash);
                Assert.AreEqual(first.FinalStateHash, third.FinalStateHash);
                CollectionAssert.AreEqual(first.CommandTrace, second.CommandTrace);
                CollectionAssert.AreEqual(first.CommandTrace, third.CommandTrace);
                CollectionAssert.AreEqual(first.ClearedFloors, second.ClearedFloors);
                Assert.AreEqual(first.Battles.Count, second.Battles.Count);
                for (int i = 0; i < first.Battles.Count; i++)
                {
                    var bCmp = OfficialStateComparer.CompareBattle(first.Battles[i].FinalBattleSnapshot, second.Battles[i].FinalBattleSnapshot);
                    Assert.IsTrue(bCmp.IsEquivalent, $"{classId} seed={seed} battle[{i}]: {string.Join("; ", bCmp.Differences)}");
                    Assert.AreEqual(first.Battles[i].BattleRngConsumed, second.Battles[i].BattleRngConsumed);
                    Assert.AreEqual(first.Battles[i].TrapsInstalled, second.Battles[i].TrapsInstalled);
                    Assert.AreEqual(first.Battles[i].TrapsFired, second.Battles[i].TrapsFired);
                    Assert.AreEqual(first.Battles[i].AutoAttackSteps, second.Battles[i].AutoAttackSteps);
                }
            }
        }

        [Test]
        public void V07_DifferentSeeds_InitializeDistinctOfficialRngStreams()
        {
            var sim = new OfficialCoreSimulator(Official);
            var a = sim.OpenBattle(new OfficialBattleSimRequest { ClassId = "NEC", EncounterId = "ENC.F1.N1", RunSeed = 1001, BattleSeed = 1001 });
            var b = sim.OpenBattle(new OfficialBattleSimRequest { ClassId = "NEC", EncounterId = "ENC.F1.N1", RunSeed = 1002, BattleSeed = 1002 });
            Assert.AreNotEqual(a.Context.Random.NextUInt(), b.Context.Random.NextUInt());
        }

        // ---------- PM-F08 (V03 / V04): 합법 명령 열거 완전성, 부작용 금지 및 오류 분류 ----------

        [Test]
        public void PM_F08_WaitingDiscard_UsesCoreQueryChoice_AndUnsupportedActiveChoice_IsNotMaskedByForfeit()
        {
            var sim = new OfficialCoreSimulator(Official);

            // 1. 공식 WaitingDiscard 상태: Core QueryChoice 후보가 ResolveDiscard로 열거되고 정상 해소된다.
            var discardAdapter = sim.OpenBattle(new OfficialBattleSimRequest { ClassId = "NEC", EncounterId = "ENC.F1.N1", RunSeed = 850, BattleSeed = 850 });
            discardAdapter.Context.ExecuteJudgment(new JudgmentInputRecord("TestWaitingDiscard"), ctx =>
            {
                ctx.RequestDiscard(1);
            }, JudgmentInputKind.Player);
            Assert.AreEqual(BattleState.WaitingDiscard, discardAdapter.Context.State);
            var discardLegal = discardAdapter.GetLegalCommands(includeForfeit: true);
            var discardCmds = discardLegal.Where(c => c.Kind == OfficialSimCommandKind.ResolveDiscard).ToList();
            Assert.AreEqual(discardAdapter.Context.Player.Deck.Hand.Count, discardCmds.Count);
            int handBefore = discardAdapter.Context.Player.Deck.Hand.Count;
            var resolved = discardAdapter.TryExecute(discardCmds[0], discardLegal, out string dDetail);
            Assert.AreEqual(OfficialSimOutcome.InProgress, resolved, dDetail);
            Assert.AreEqual(BattleState.PlayerPhase, discardAdapter.Context.State);
            Assert.AreEqual(handBefore - 1, discardAdapter.Context.Player.Deck.Hand.Count);

            // 2. WaitingDiscard 이외의 비지원 ActiveChoice 상태: 포기 명령만으로 은폐하지 않고 빈 목록 반환 + SimulationError로 노출
            var unsupported = PrepareTwoAttackerBattle(sim, seed: 851);
            unsupported.Context.ExecuteJudgment(new JudgmentInputRecord("TestUnsupportedChoice"), ctx =>
            {
                Assert.IsTrue(ctx.RequestChoice<int>(_ => true, (_, __) => { }));
            }, JudgmentInputKind.Player);
            Assert.IsNotNull(unsupported.Context.ActiveChoice);
            Assert.AreEqual(OfficialSimOutcome.AwaitingChoice, unsupported.ClassifyCurrentBattleOutcome(out _));
            Assert.IsEmpty(unsupported.GetLegalCommands(includeForfeit: true), "비지원 ActiveChoice에서 Forfeit만 남겨 진행 불가를 은폐하면 안 된다");
        }

        [Test]
        public void PM_F08_Enumeration_CardInputFlowPickUndo_HasZeroCoreStateAndRngSideEffects()
        {
            var sim = new OfficialCoreSimulator(Official);
            var adapter = PrepareTwoAttackerBattle(sim, seed: 860);
            adapter.Context.Player.CurrentCrystal = 9;
            // 대상 지정/희생/함정 등 다단계 CardInputFlow 카드 추가
            string[] extraCards = { "RD15_C_NEC_SK01", "RD15_C_COM_TR03" };
            foreach (string id in extraCards)
            {
                var def = adapter.Context.Cards.Get(id);
                if (def != null) adapter.Context.Player.Deck.AddToHand(def.CreateCard(adapter.Context.Player.Deck.NextInstanceId()));
            }

            var beforeSnap = adapter.CaptureBattleStateSnapshot();
            var beforeRng = adapter.Context.Random.CaptureState();
            for (int i = 0; i < 3; i++)
            {
                var legal = adapter.GetLegalCommands(includeForfeit: true);
                Assert.IsNotEmpty(legal);
            }
            var afterSnap = adapter.CaptureBattleStateSnapshot();
            var cmp = OfficialStateComparer.CompareBattle(beforeSnap, afterSnap);
            Assert.IsTrue(cmp.IsEquivalent, "열거만으로 Core 상태가 변하면 안 된다: " + string.Join("; ", cmp.Differences));
            Assert.AreEqual(beforeRng, adapter.Context.Random.CaptureState(), "열거만으로 RNG가 소비되면 안 된다");
        }

        [Test]
        public void PM_F08_ErrorClassification_CheckpointSaveBlocked_ShopCancelFailure_AndEventIntermediateAndCardChoice()
        {
            var sim = new OfficialCoreSimulator(Official);
            var basePolicy = new MinimalOfficialTestPolicy();

            // 1. 공식 체크포인트 저장 실패(SaveBlocked) -> SimulationError("simulation_error"), 절대 Defeat/IllegalCommand 아님!
            {
                var failingFs = new SimMemoryFileSystem();
                // 초기 시작 저장 성공 이후 첫 노드 진입/완료 저장에서 IOException 주입
                failingFs.ShouldFailWrite = (_, count) => count >= 2;
                var res = sim.Run(new OfficialSimRequest
                {
                    ClassId = "NEC",
                    Seed = 2026,
                    Scope = OfficialSimScope.SingleBattle,
                    MaxFloor = 1,
                    MemoryFileSystem = failingFs
                }, basePolicy);
                Assert.AreEqual(OfficialSimOutcome.SimulationError, res.Outcome);
                Assert.AreEqual(BattleOutcomeClassification.SimulationError, res.Classification);
                Assert.AreEqual("simulation_error", res.Classification);
                Assert.AreEqual("CHECKPOINT_SAVE_FAILED", res.ErrorCode);
                Assert.AreEqual(0, res.IllegalCommandAttempts, "저장 실패를 정책 불법 명령으로 오분류하면 안 된다");
                Assert.AreNotEqual(OfficialSimOutcome.Defeat, res.Outcome);
            }

            // 2. TryCancelShopRemoval 비정상 거부(대기 없는 상태에서 취소 실행) -> SimulationError("SHOP_CANCEL_REMOVAL_FAILED"), 무시 금지!
            {
                var (ck, evData, _) = OpenShopWithOneCardDeck(sim, gold: 100);
                IReadOnlyList<string> spCards = null;
                BattleContext spBattle = null;
                int lethalGen = 0;
                IReadOnlyList<string> evCards = null;
                var dummyResult = new OfficialSimResult();
                var cancelCmd = new OfficialSimCommand(OfficialSimCommandKind.ShopCancelLethalRemove, "shop:cancel_lethal_remove");
                var outStatus = sim.ExecuteRunCommand(ck, evData, cancelCmd, new OfficialSimRequest(), basePolicy, dummyResult, ref spCards, ref spBattle, ref lethalGen, ref evCards, out string reason, out string errCode);
                Assert.AreEqual(OfficialSimOutcome.SimulationError, outStatus, reason);
                Assert.AreEqual("SHOP_CANCEL_REMOVAL_FAILED", errCode);
                Assert.That(reason, Does.Contain("NoPendingConfirmation"));
                Assert.AreEqual(0, dummyResult.IllegalCommandAttempts);
            }

            // 3. EVT_DARK_WAGER 중간 선택지(0=회복 16, 1=골드 +20) 열거·실행 일치 검증 (PM-F08 핵심 버그 수정 검증)
            {
                int wagerFloor = Enumerable.Range(1, 5).First(f => Official.Events["EVT_DARK_WAGER"].IsEligibleOnFloor(f));
                var (ck, evData) = OpenSpecificEventNode(sim, "EVT_DARK_WAGER", seed: 42, floor: wagerFloor, node: 4, startHp: 50, forceIntermediate: true);
                var legal = OfficialCommandEnumerator.EnumerateRun(ck, Official, evData, null, 0, out var phase, out _, out _, out _, out var evState);
                Assert.AreEqual(OfficialSimPhase.EventIntermediateChoice, phase);
                Assert.IsTrue(evState.NeedsIntermediateChoice);
                var interCmds = legal.Where(c => c.Kind == OfficialSimCommandKind.EventIntermediateChoice).ToList();
                CollectionAssert.AreEqual(new int?[] { 0, 1 }, interCmds.Select(c => c.ChoiceIndex).ToArray(), "EVT_DARK_WAGER 중간 선택은 0(회복)/1(골드)이어야 한다");

                int goldBefore = ck.Run.Gold;
                IReadOnlyList<string> spCards = null;
                BattleContext spBattle = null;
                int lethalGen = 0;
                IReadOnlyList<string> evCards = null;
                var dummyResult = new OfficialSimResult();
                var goldChoice = interCmds.Single(c => c.ChoiceIndex == 1);
                var execOut = sim.ExecuteRunCommand(ck, evData, goldChoice, new OfficialSimRequest(), basePolicy, dummyResult, ref spCards, ref spBattle, ref lethalGen, ref evCards, out string reason, out string errCode);
                Assert.AreEqual(OfficialSimOutcome.InProgress, execOut, errCode + ":" + reason);
                Assert.AreEqual(goldBefore + 20, ck.Run.Gold);
                Assert.IsTrue(ck.Run.HasConfirmedNodeEffect(ck.Run.CurrentNodeId));
            }

            // 4. EVT_DEVIL_PACT 1번 선택 후 EventCardChoice(NeedsCardChoice) 열거·실행 완전성 검증 (Inspect 누락 보완 검증)
            {
                int devilFloor = Enumerable.Range(1, 5).First(f => Official.Events["EVT_DEVIL_PACT"].IsEligibleOnFloor(f));
                var (ck, evData) = OpenSpecificEventNode(sim, "EVT_DEVIL_PACT", seed: 43, floor: devilFloor, node: 4, startHp: 80, forceIntermediate: false);
                var legal1 = OfficialCommandEnumerator.EnumerateRun(ck, Official, evData, null, 0, out var phase1, out _, out _, out _, out _);
                Assert.AreEqual(OfficialSimPhase.Event, phase1);
                var opt1 = legal1.Single(c => c.Kind == OfficialSimCommandKind.EventSelectOption && c.ChoiceIndex == 1);

                IReadOnlyList<string> spCards = null;
                BattleContext spBattle = null;
                int lethalGen = 0;
                IReadOnlyList<string> evCards = null;
                var dummyResult = new OfficialSimResult();
                var out1 = sim.ExecuteRunCommand(ck, evData, opt1, new OfficialSimRequest(), basePolicy, dummyResult, ref spCards, ref spBattle, ref lethalGen, ref evCards, out string r1, out string e1);
                Assert.AreEqual(OfficialSimOutcome.InProgress, out1, e1 + ":" + r1);

                // pendingEventCardChoices를 넘기지 않고 null로 호출해도 OfficialRunSave 캡처 교차 확인으로 EventCardChoice를 열거해야 한다!
                var legal2 = OfficialCommandEnumerator.EnumerateRun(ck, Official, evData, null, 0, out var phase2, out _, out _, out _, out var evState2, pendingEventCardChoices: null);
                Assert.AreEqual(OfficialSimPhase.EventCardChoice, phase2);
                Assert.IsTrue(evState2.NeedsCardChoice);
                Assert.AreEqual(3, legal2.Count(c => c.Kind == OfficialSimCommandKind.EventChooseCard));
                Assert.AreEqual(1, legal2.Count(c => c.Kind == OfficialSimCommandKind.EventSkipCard));

                int deckBefore = ck.Run.Deck.Count;
                var pickCard = legal2.First(c => c.Kind == OfficialSimCommandKind.EventChooseCard);
                var out2 = sim.ExecuteRunCommand(ck, evData, pickCard, new OfficialSimRequest(), basePolicy, dummyResult, ref spCards, ref spBattle, ref lethalGen, ref evCards, out string r2, out string e2);
                Assert.AreEqual(OfficialSimOutcome.InProgress, out2, e2 + ":" + r2);
                Assert.AreEqual(deckBefore + 1, ck.Run.Deck.Count);
                Assert.IsTrue(ck.Run.HasConfirmedNodeEffect(ck.Run.CurrentNodeId));
            }
        }

        // ---------- V09 / V15 (FV-01): 공식 자동 공격 vs 수동 공격 동등성 + 멈춤 사유 7종 + Busy ----------

        [Test]
        public void V09_V15_FV01_SimulatorAutoAttack_EqualsManualAttacks_AcrossClassesAndEncounterKinds(
            [Values("NEC", "ELE", "BEA", "HOL")] string classId,
            [Values] OfficialEncounterKind encounterKind)
        {
            var encounters = Official.MapSlots
                .Where(s => !string.IsNullOrEmpty(s.EncounterId))
                .Select(s => s.EncounterId)
                .Distinct(StringComparer.Ordinal)
                .Where(id => Official.Combat.Encounter(id).Kind == encounterKind)
                .OrderBy(id => id, StringComparer.Ordinal)
                .ToArray();
            Assert.IsNotEmpty(encounters);

            var sim = new OfficialCoreSimulator(Official);
            const int sampleSeeds = 50;
            int totalAttacks = 0;

            for (int seed = 1; seed <= sampleSeeds; seed++)
            {
                string encounterId = encounters[seed % encounters.Length];
                var autoAdapter = PrepareAutoAttackAdapter(sim, classId, encounterId, seed);
                var manualAdapter = PrepareAutoAttackAdapter(sim, classId, encounterId, seed);
                var preCmp = OfficialStateComparer.CompareBattle(autoAdapter.CaptureBattleStateSnapshot(), manualAdapter.CaptureBattleStateSnapshot());
                Assert.IsTrue(preCmp.IsEquivalent, $"{classId} {encounterId} seed={seed} pre: {string.Join("; ", preCmp.Differences)}");

                int turnBefore = autoAdapter.Context.Turn;
                var autoRun = autoAdapter.RunAutoAttackAll();
                totalAttacks += autoRun.ExecutedPairs.Count;

                foreach (var (allyId, enemyId) in autoRun.ExecutedPairs)
                {
                    var legal = manualAdapter.GetLegalCommands();
                    var atkCmd = legal.Single(c => c.Kind == OfficialSimCommandKind.Attack
                        && c.AttackerUnitId == allyId && c.TargetUnitId == enemyId);
                    var stepOut = manualAdapter.TryExecute(atkCmd, legal, out string detail);
                    Assert.AreNotEqual(OfficialSimOutcome.IllegalCommand, stepOut, detail);
                    Assert.AreNotEqual(OfficialSimOutcome.SimulationError, stepOut, detail);
                }

                var postCmp = OfficialStateComparer.CompareBattle(autoAdapter.CaptureBattleStateSnapshot(), manualAdapter.CaptureBattleStateSnapshot());
                Assert.IsTrue(postCmp.IsEquivalent, $"{classId} {encounterId} seed={seed} post: {string.Join("; ", postCmp.Differences)}");
                Assert.AreEqual(postCmp.SummaryHashA, postCmp.SummaryHashB);
                CollectionAssert.AreEqual(NormalizeEvents(autoAdapter.Events), NormalizeEvents(manualAdapter.Events), $"{classId} {encounterId} seed={seed} events");

                if (autoAdapter.Context.Outcome == BattleOutcome.None)
                {
                    Assert.AreEqual(turnBefore, autoRun.TurnAfter, "자동 공격은 턴을 끝내지 않는다");
                    Assert.AreEqual(BattleState.PlayerPhase, autoRun.StateAfter);
                }
            }

            Assert.Greater(totalAttacks, 0, "표본에서 실제 자동 공격 실행이 발생해야 한다");
        }

        [Test]
        public void V09_V15_FV01_AllSevenStopReasonsAndBusy_AreVerifiedThroughSimulatorAdapter()
        {
            var sim = new OfficialCoreSimulator(Official);

            // 1. NoAttacker
            var noAtk = sim.OpenBattle(new OfficialBattleSimRequest { ClassId = "NEC", EncounterId = "ENC.F1.N1", RunSeed = 10, BattleSeed = 10 });
            var noAtkRes = noAtk.RunAutoAttackAll();
            Assert.AreEqual(AutoAttackStop.NoAttacker, noAtkRes.StopReason);
            Assert.IsEmpty(noAtkRes.ExecutedPairs);

            // 2. StopRequested
            var stopReq = PrepareTwoAttackerBattle(sim, seed: 20);
            var stopRes = stopReq.RunAutoAttackAll(stepIndex => stepIndex == 1);
            Assert.AreEqual(AutoAttackStop.StopRequested, stopRes.StopReason);
            Assert.AreEqual(1, stopRes.ExecutedPairs.Count);
            Assert.AreEqual(AutoAttackStop.None, stopReq.Session.NextAutoAttack(null).Stop);

            // 3. BattleEnded
            var ended = PrepareTwoAttackerBattle(sim, seed: 30);
            foreach (var enemy in ended.Context.Enemies.ToArray()) enemy.CurrentHP = 1;
            var endedRes = ended.RunAutoAttackAll();
            Assert.AreEqual(AutoAttackStop.BattleEnded, endedRes.StopReason);
            Assert.AreEqual(BattleOutcome.Victory, ended.Context.Outcome);

            // 4. NoTarget
            var noTarget = PrepareTwoAttackerBattle(sim, seed: 40);
            foreach (var enemy in noTarget.Context.Enemies.ToArray()) enemy.Flags.Untargetable = true;
            var noTargetRes = noTarget.RunAutoAttackAll();
            Assert.AreEqual(AutoAttackStop.NoTarget, noTargetRes.StopReason);

            // 5. AwaitChoice
            var awaitChoice = PrepareTwoAttackerBattle(sim, seed: 50);
            awaitChoice.Context.ExecuteJudgment(new JudgmentInputRecord("TestChoice"), ctx =>
            {
                Assert.IsTrue(ctx.RequestChoice<int>(_ => true, (_, __) => { }));
            }, JudgmentInputKind.Player);
            Assert.IsNotNull(awaitChoice.Context.ActiveChoice);
            Assert.AreEqual(AutoAttackStop.AwaitChoice, awaitChoice.RunAutoAttackAll().StopReason);
            Assert.AreEqual(OfficialSimOutcome.AwaitingChoice, awaitChoice.ClassifyCurrentBattleOutcome(out _));

            // 6. EmergencyStopped
            var emergency = PrepareTwoAttackerBattle(sim, seed: 60);
            TriggerCoreEmergencyStop(emergency.Context);
            Assert.AreEqual(AutoAttackStop.EmergencyStopped, emergency.RunAutoAttackAll().StopReason);
            Assert.AreEqual(OfficialSimOutcome.SimulationError, emergency.ClassifyCurrentBattleOutcome(out _));

            // 7. SessionClosed
            var closed = PrepareTwoAttackerBattle(sim, seed: 70);
            closed.Session.Close();
            Assert.AreEqual(AutoAttackStop.SessionClosed, closed.RunAutoAttackAll().StopReason);

            // 8. Busy
            var busy = PrepareTwoAttackerBattle(sim, seed: 80);
            busy.Session.Pause();
            Assert.AreEqual(AutoAttackStop.Busy, busy.RunAutoAttackAll().StopReason);
        }

        // ---------- V10 (DC-TRP-12): 함정 설치·한도·발동·자동 공격 상호작용 ----------

        [Test]
        public void V10_DC_TRP_12_TrapInstallLimitFiringAndNoDuplicateFire_UseOfficialCoreRules()
        {
            var sim = new OfficialCoreSimulator(Official);
            var adapter = sim.OpenBattle(new OfficialBattleSimRequest
            {
                ClassId = "BEA",
                EncounterId = "ENC.F1.N1",
                RunSeed = 301,
                BattleSeed = 301
            });

            var ctx = adapter.Context;
            ctx.Player.CurrentCrystal = 9;
            string[] trapIds = { "RD15_C_BEA_TR01", "RD15_C_BEA_TR01", "RD15_C_COM_TR01", "RD15_C_COM_TR01" };
            var trapCards = new List<RuntimeCard>();
            foreach (string id in trapIds)
            {
                var card = ctx.Cards.Get(id).CreateCard(ctx.Player.Deck.NextInstanceId());
                Assert.IsTrue(ctx.Player.Deck.AddToHand(card), id);
                trapCards.Add(card);
            }

            for (int i = 0; i < TrapZone.Limit; i++)
            {
                var legal = adapter.GetLegalCommands();
                var installCmd = legal.Single(c => c.Kind == OfficialSimCommandKind.PlayCard && c.CardInstanceId == trapCards[i].InstanceId);
                Assert.AreEqual(CardInputType.Trap, installCmd.CardInputType);
                int crystalBefore = ctx.Player.CurrentCrystal;
                int expectedCost = CardPlayer.ResolveCost(ctx, trapCards[i]);
                var outcome = adapter.TryExecute(installCmd, legal, out string detail);
                Assert.AreNotEqual(OfficialSimOutcome.IllegalCommand, outcome, detail);
                Assert.AreNotEqual(OfficialSimOutcome.SimulationError, outcome, detail);
                Assert.AreEqual(crystalBefore - expectedCost, ctx.Player.CurrentCrystal);
                Assert.AreEqual(i + 1, ctx.Traps.Installed.Count);
            }

            Assert.IsTrue(ctx.Traps.IsFull);
            var legalAtFull = adapter.GetLegalCommands();
            Assert.IsFalse(legalAtFull.Any(c => c.CardInstanceId == trapCards[3].InstanceId));
            var snapAtFull = adapter.CaptureBattleStateSnapshot();
            var forgedFourth = new OfficialSimCommand(
                OfficialSimCommandKind.PlayCard,
                "battle:play:" + trapCards[3].InstanceId + ":" + trapCards[3].CardId + ":-",
                cardInstanceId: trapCards[3].InstanceId,
                cardId: trapCards[3].CardId,
                cardInputType: CardInputType.Trap);
            Assert.AreEqual(OfficialSimOutcome.IllegalCommand, adapter.TryExecute(forgedFourth, legalAtFull, out _));
            Assert.IsTrue(OfficialStateComparer.CompareBattle(snapAtFull, adapter.CaptureBattleStateSnapshot()).IsEquivalent);

            foreach (var enemy in ctx.Enemies) enemy.CurrentHP = 100;
            var endTurn = legalAtFull.Single(c => c.Kind == OfficialSimCommandKind.EndTurn);
            var afterTurn = adapter.TryExecute(endTurn, legalAtFull, out string endDetail);
            Assert.AreNotEqual(OfficialSimOutcome.SimulationError, afterTurn, endDetail);
            Assert.AreEqual(BattleOutcome.None, ctx.Outcome);
            var (installed, fired) = adapter.CountTrapEvents();
            Assert.AreEqual(3, installed);
            Assert.Greater(fired, 0);
            Assert.AreEqual(3 - fired, ctx.Traps.Installed.Count);
        }

        [Test]
        public void V10_TrapInteractionWithAutoAttack_MatchesManualAttackExactly()
        {
            var sim = new OfficialCoreSimulator(Official);
            OfficialBattleSessionAdapter Setup()
            {
                var a = sim.OpenBattle(new OfficialBattleSimRequest { ClassId = "BEA", EncounterId = "ENC.F1.N2", RunSeed = 310, BattleSeed = 310 });
                GiveAndPlay(a, "RD15_C_BEA_SM01");
                GiveAndPlay(a, "RD15_C_COM_TR03");
                a.Context.Player.Statuses.Apply(StatusType.Shield, 99, a.Context);
                Assert.IsTrue(a.Session.TryEndTurn());
                foreach (var e in a.Context.Enemies) e.CurrentHP = 1;
                return a;
            }

            var autoAdapter = Setup();
            var manualAdapter = Setup();
            Assert.IsTrue(OfficialStateComparer.CompareBattle(autoAdapter.CaptureBattleStateSnapshot(), manualAdapter.CaptureBattleStateSnapshot()).IsEquivalent);

            var autoRun = autoAdapter.RunAutoAttackAll();
            Assert.IsNotEmpty(autoRun.ExecutedPairs);
            foreach (var (allyId, enemyId) in autoRun.ExecutedPairs)
            {
                var legal = manualAdapter.GetLegalCommands();
                var cmd = legal.Single(c => c.Kind == OfficialSimCommandKind.Attack && c.AttackerUnitId == allyId && c.TargetUnitId == enemyId);
                manualAdapter.TryExecute(cmd, legal, out _);
            }

            var postCmp = OfficialStateComparer.CompareBattle(autoAdapter.CaptureBattleStateSnapshot(), manualAdapter.CaptureBattleStateSnapshot());
            Assert.IsTrue(postCmp.IsEquivalent, string.Join("; ", postCmp.Differences));
            CollectionAssert.AreEqual(NormalizeEvents(autoAdapter.Events), NormalizeEvents(manualAdapter.Events));
            Assert.AreEqual(autoAdapter.CountTrapEvents(), manualAdapter.CountTrapEvents());
        }

        // ---------- V11: 결과 및 오류 분류 엄격 분리 ----------

        [Test]
        public void V11_OutcomeClassification_StrictlySeparatesVictoryDefeatForfeitUnfinishedIllegalAndSimulationError()
        {
            var sim = new OfficialCoreSimulator(Official);

            // 1. Forfeit
            var forfeitPolicy = new ScriptedCommandPolicy("test-forfeit", new Func<OfficialSimState, IReadOnlyList<OfficialSimCommand>, OfficialSimCommand>[]
            {
                (_, legal) => legal.Single(c => c.Kind == OfficialSimCommandKind.Forfeit)
            });
            var forfeitRes = sim.RunBattle(new OfficialBattleSimRequest { ClassId = "NEC", EncounterId = "ENC.F1.N1", RunSeed = 500, BattleSeed = 500 }, forfeitPolicy);
            Assert.AreEqual(OfficialSimOutcome.Forfeited, forfeitRes.Outcome, $"{forfeitRes.ErrorCode} | {forfeitRes.ErrorDetail} | {forfeitRes.EndReason}");
            Assert.AreEqual("Forfeited", forfeitRes.Classification);
            Assert.AreNotEqual(OfficialSimOutcome.Defeat, forfeitRes.Outcome);

            // 2. Unfinished (기술적 턴 안전 제한 -> 공식 패배 금지)
            var passOnlyPolicy = new ScriptedCommandPolicy("test-end-turn-only", Array.Empty<Func<OfficialSimState, IReadOnlyList<OfficialSimCommand>, OfficialSimCommand>>());
            var unfinishedRes = sim.RunBattle(new OfficialBattleSimRequest
            {
                ClassId = "HOL",
                EncounterId = "ENC.F1.N1",
                RunSeed = 501,
                BattleSeed = 501,
                MaxBattleTurnsSafetyLimit = 1
            }, passOnlyPolicy);
            Assert.AreEqual(OfficialSimOutcome.Unfinished, unfinishedRes.Outcome);
            Assert.AreEqual("Unfinished", unfinishedRes.Classification);
            Assert.That(unfinishedRes.EndReason, Does.StartWith("TurnSafetyCap:"));
            Assert.AreNotEqual(OfficialSimOutcome.Defeat, unfinishedRes.Outcome);

            // 3. Defeat (HP 0 공식 패배)
            var defeatRes = sim.RunBattle(new OfficialBattleSimRequest
            {
                ClassId = "NEC",
                EncounterId = "ENC.F1.N1",
                RunSeed = 502,
                BattleSeed = 502,
                MaxBattleTurnsSafetyLimit = 100
            }, passOnlyPolicy);
            Assert.AreEqual(OfficialSimOutcome.Defeat, defeatRes.Outcome);
            Assert.AreEqual("Defeat", defeatRes.Classification);
            Assert.AreEqual("HPDepleted", defeatRes.EndReason);
            Assert.LessOrEqual(defeatRes.FinalHp, 0);

            // 4. SimulationError (큐 비상 중단 -> simulation_error)
            var emergencyAdapter = sim.OpenBattle(new OfficialBattleSimRequest { ClassId = "NEC", EncounterId = "ENC.F1.N1", RunSeed = 503, BattleSeed = 503 });
            TriggerCoreEmergencyStop(emergencyAdapter.Context);
            var emergencyOut = emergencyAdapter.ClassifyCurrentBattleOutcome(out string emDetail);
            Assert.AreEqual(OfficialSimOutcome.SimulationError, emergencyOut, emDetail);
            Assert.AreEqual(BattleOutcomeClassification.SimulationError, OfficialCoreSimulator.ClassificationOf(emergencyOut));
            Assert.AreEqual("simulation_error", OfficialCoreSimulator.ClassificationOf(emergencyOut));

            // 5. 정책 예외 -> SimulationError
            var throwingPolicy = new ScriptedCommandPolicy("test-throw", new Func<OfficialSimState, IReadOnlyList<OfficialSimCommand>, OfficialSimCommand>[]
            {
                (_, __) => throw new InvalidOperationException("simulated policy failure")
            });
            var errRes = sim.RunBattle(new OfficialBattleSimRequest { ClassId = "NEC", EncounterId = "ENC.F1.N1", RunSeed = 504, BattleSeed = 504 }, throwingPolicy);
            Assert.AreEqual(OfficialSimOutcome.SimulationError, errRes.Outcome);
            Assert.AreEqual("simulation_error", errRes.Classification);
            Assert.AreEqual("UNHANDLED_EXCEPTION", errRes.ErrorCode);
        }

        // ---------- PM-F01 / PM-F02 / PM-F04 (V09 / V10): 공식 회귀 시험 및 기존 원시 실패 5건 보존 ----------

        /// <summary>
        /// PM-F04: 기존 LegacyBotRegression 5건(T09 원시 FAIL 3건 + 레거시 골드 FAIL 1건 + 기존 PASS 1건)이
        /// 삭제·수정·Skip·Category 변경 없이 그대로 보존됨을 확인한다.
        /// </summary>
        [Test]
        public void V13_T09_OriginalLegacyBotRegressionTests_RemainPreservedUnmodified()
        {
            var expectedLegacyTests = new (Type owner, string method)[]
            {
                // T09 원시 FAIL 3건
                (typeof(DarkLegion.Tests.EditMode.RunTests), "FiveFloorQa_CompletesFirstFloorAndEntersSecondFloor"),
                (typeof(DarkLegion.Tests.EditMode.RunTests), "FiveFloorQa_CompletesSecondFloorAndEntersThirdFloor"),
                (typeof(DarkLegion.Tests.EditMode.RunTests), "FiveFloorQa_CompletesThirdFloorAndEntersFourthFloor"),
                // 별도 레거시 골드 FAIL 1건 (Expected 74 vs Official 40)
                (typeof(SimPolicyTests), "NecBot_Seed2026Floor1_StillSkipsShopPurchases"),
                // 기존 PASS 1건
                (typeof(SimPolicyTests), "SaveFailed_Seed2389_IsLethalEventNotASaveBug")
            };

            foreach (var (owner, name) in expectedLegacyTests)
            {
                var mi = owner.GetMethod(name);
                Assert.IsNotNull(mi, $"기존 LegacyBotRegression 시험 보존 필요: {owner.Name}.{name}");
                var cats = mi.GetCustomAttributes(typeof(CategoryAttribute), false).Cast<CategoryAttribute>().Select(a => a.Name).ToArray();
                CollectionAssert.Contains(cats, "LegacyBotRegression", $"Category 보존 필요: {owner.Name}.{name}");
                Assert.IsEmpty(mi.GetCustomAttributes(typeof(IgnoreAttribute), false), $"Ignore/Skip 추가 금지: {owner.Name}.{name}");
            }
        }

        /// <summary>
        /// PM-F04: 기존 SimPolicyTests.NecBot_Seed2026Floor1_StillSkipsShopPurchases(Expected 74 vs Actual 40) 공식 대체 검증.
        /// 공식 경제 계약(<see cref="BattleRewardEconomy.FloorBaselineSupply"/>(1) = 일반 8G × 3 + 정예 16G + 보스 0G = 40G, RD-12 §5, RD-21 §16)을 대조한다.
        /// </summary>
        [Test]
        public void V12_OfficialReplacement_Floor1ProgressionAndOfficialGold40_NoShopPurchase()
        {
            // 공식 경제 계약 산출 검산: 1층 일반 3회 × 8G + 정예 1회 × 16G + 보스 0G = 40G
            int officialFloor1Gold =
                BattleRewardEconomy.NormalBattlesPerFloor * BattleRewardEconomy.GoldFor(BattleRewardKind.Normal, 1)
                + BattleRewardEconomy.EliteBattlesPerFloor * BattleRewardEconomy.GoldFor(BattleRewardKind.Elite, 1)
                + BattleRewardEconomy.GoldFor(BattleRewardKind.Boss, 1);
            Assert.AreEqual(40, officialFloor1Gold);
            Assert.AreEqual(40, BattleRewardEconomy.FloorBaselineSupply(1));

            var sim = new OfficialCoreSimulator(Official);
            var req = new OfficialSimRequest
            {
                ClassId = "NEC",
                Seed = 2026,
                Scope = OfficialSimScope.UpToFloor,
                MaxFloor = 1
            };
            var first = sim.Run(req, new MinimalOfficialTestPolicy(skipShopPurchases: true));
            var second = sim.Run(req, new MinimalOfficialTestPolicy(skipShopPurchases: true));

            Assert.IsTrue(OfficialStateComparer.CompareRun(first.FinalRunSnapshot, second.FinalRunSnapshot).IsEquivalent);
            Assert.AreEqual(first.FinalStateHash, second.FinalStateHash);
            Assert.AreEqual(0, first.IllegalCommandAttempts);
            Assert.AreEqual(OfficialSimOutcome.ScopeCompleted, first.Outcome, first.EndReason);
            Assert.AreEqual("ReachedTargetFloor", first.EndReason);
            Assert.AreEqual("F2-N1", first.FinalNodeId);
            Assert.AreEqual(9, first.NodesCompleted);
            CollectionAssert.AreEqual(new[] { 1 }, first.ClearedFloors);
            Assert.AreEqual(officialFloor1Gold, first.FinalGold);
            CollectionAssert.Contains(first.FinalRelicIds, "RD17-S01");
            Assert.GreaterOrEqual(first.FinalRelicIds.Count, 3, "시작 유물 1 + 1층 정예 1 + 1층 보스 1");
        }

        /// <summary>
        /// 기존 SimPolicyTests.SaveFailed_Seed2389_IsLethalEventNotASaveBug 공식 대체 검증.
        /// HOL 시드 2389 공식 런에서 저장 오류(CHECKPOINT_SAVE_BLOCKED / SimulationError) 없이 공식 규칙 결과로 종결됨을 검증한다.
        /// </summary>
        [Test]
        public void V12_OfficialReplacement_HolSeed2389_TerminatesWithoutSaveOrSimulationError()
        {
            var sim = new OfficialCoreSimulator(Official);
            var first = sim.Run(new OfficialSimRequest
            {
                ClassId = "HOL",
                Seed = 2389,
                Scope = OfficialSimScope.FullRun,
                MaxFloor = 5
            }, new MinimalOfficialTestPolicy(skipShopPurchases: true));
            var second = sim.Run(new OfficialSimRequest
            {
                ClassId = "HOL",
                Seed = 2389,
                Scope = OfficialSimScope.FullRun,
                MaxFloor = 5
            }, new MinimalOfficialTestPolicy(skipShopPurchases: true));

            Assert.IsTrue(OfficialStateComparer.CompareRun(first.FinalRunSnapshot, second.FinalRunSnapshot).IsEquivalent);
            Assert.AreEqual(0, first.IllegalCommandAttempts);
            Assert.AreNotEqual(OfficialSimOutcome.SimulationError, first.Outcome, first.ErrorDetail);
            Assert.AreNotEqual(OfficialSimOutcome.IllegalCommand, first.Outcome, first.EndReason);
            Assert.That(first.Outcome, Is.EqualTo(OfficialSimOutcome.Defeat).Or.EqualTo(OfficialSimOutcome.Victory));
            if (first.Outcome == OfficialSimOutcome.Defeat)
            {
                Assert.AreEqual("HPDepleted", first.EndReason);
                Assert.LessOrEqual(first.FinalHp, 0);
            }
            TestContext.WriteLine($"HOL seed=2389 official: outcome={first.Outcome} reason={first.EndReason} floor={first.FloorReached} nodes={first.NodesCompleted} next={first.FinalNodeId} hp={first.FinalHp}");
        }

        /// <summary>
        /// PM-F01: 2층 완료 공식 회귀 시험(조기 패배·포기·미종료 허용 금지).
        /// 공식 NEC 시드 2026이 합법 명령만으로 1·2층(18노드)을 완료하고 F3-N1에 진입함을 명시적으로 검증한다.
        /// </summary>
        [Test]
        public void V12_OfficialReplacement_Floor2Completion_NecSeed2026()
        {
            Assert.IsFalse(Official.MapSlots.Any(s => string.Equals(s.Kind, "Sanctuary", StringComparison.OrdinalIgnoreCase)));

            var sim = new OfficialCoreSimulator(Official);
            var req = new OfficialSimRequest
            {
                ClassId = "NEC",
                Seed = 2026L,
                Scope = OfficialSimScope.UpToFloor,
                MaxFloor = 2
            };
            var first = sim.Run(req, new MinimalOfficialTestPolicy(skipShopPurchases: false));
            var second = sim.Run(req, new MinimalOfficialTestPolicy(skipShopPurchases: false));

            var cmp = OfficialStateComparer.CompareRun(first.FinalRunSnapshot, second.FinalRunSnapshot);
            Assert.IsTrue(cmp.IsEquivalent, string.Join("; ", cmp.Differences));
            CollectionAssert.AreEqual(first.CommandTrace, second.CommandTrace);
            Assert.AreEqual(0, first.IllegalCommandAttempts);
            Assert.AreEqual(OfficialSimOutcome.ScopeCompleted, first.Outcome, "2층 완료 시험은 조기 패배/포기/미종료를 PASS로 허용하지 않는다: " + first.EndReason);
            Assert.AreEqual("ScopeCompleted", first.Classification);
            Assert.AreEqual("ReachedTargetFloor", first.EndReason);
            Assert.AreEqual(18, first.NodesCompleted);
            Assert.AreEqual("F3-N1", first.FinalNodeId);
            Assert.AreEqual(3, first.FloorReached);
            CollectionAssert.AreEqual(new[] { 1, 2 }, first.ClearedFloors);
            Assert.IsTrue(first.Battles.All(b => b.CoreOutcome == BattleOutcome.Victory && b.SimOutcome == OfficialSimOutcome.Victory), "강제 승리 없이 모든 전투가 공식 Victory여야 한다");
            TestContext.WriteLine($"PM-F01 NEC seed=2026 F2 completion: outcome={first.Outcome} nodes={first.NodesCompleted} next={first.FinalNodeId} hp={first.FinalHp}/{first.FinalMaxHp} gold={first.FinalGold} cleared=[{string.Join(",", first.ClearedFloors)}]");
        }

        /// <summary>
        /// PM-F02 (A): 정상 패배 및 오류 분리 검증.
        /// NEC 시드 2는 최소 시험 정책으로 1층 완주 후 F2-N7에서 정상 HP 소진 패배(노드 15, 완료 층 [1], 오류 0)로 종결된다.
        /// 3층 완주 검증과 엄격히 분리하며, 실제 패배 결과를 보존한다.
        /// </summary>
        [Test]
        public void V12_OfficialReplacement_NormalDefeatAndErrorSeparation_NecSeed2()
        {
            Assert.IsFalse(Official.MapSlots.Any(s => string.Equals(s.Kind, "Sanctuary", StringComparison.OrdinalIgnoreCase)));

            var sim = new OfficialCoreSimulator(Official);
            var req = new OfficialSimRequest
            {
                ClassId = "NEC",
                Seed = 2L,
                Scope = OfficialSimScope.UpToFloor,
                MaxFloor = 3
            };
            var first = sim.Run(req, new MinimalOfficialTestPolicy(skipShopPurchases: false));
            var second = sim.Run(req, new MinimalOfficialTestPolicy(skipShopPurchases: false));

            var cmp = OfficialStateComparer.CompareRun(first.FinalRunSnapshot, second.FinalRunSnapshot);
            Assert.IsTrue(cmp.IsEquivalent, string.Join("; ", cmp.Differences));
            CollectionAssert.AreEqual(first.CommandTrace, second.CommandTrace);
            Assert.AreEqual(0, first.IllegalCommandAttempts);
            Assert.AreEqual(OfficialSimOutcome.Defeat, first.Outcome);
            Assert.AreEqual("Defeat", first.Classification);
            Assert.AreEqual("HPDepleted", first.EndReason);
            Assert.AreEqual(2, first.FloorReached);
            Assert.AreEqual(15, first.NodesCompleted);
            Assert.AreEqual("F2-N7", first.FinalNodeId);
            Assert.LessOrEqual(first.FinalHp, 0);
            CollectionAssert.AreEqual(new[] { 1 }, first.ClearedFloors);
            TestContext.WriteLine($"PM-F02(A) NEC seed=2 normal defeat: outcome={first.Outcome} reason={first.EndReason} nodes={first.NodesCompleted} next={first.FinalNodeId} cleared=[{string.Join(",", first.ClearedFloors)}]");
        }

        /// <summary>
        /// PM-F02 (B 경계 관측): 최소 시험 정책의 3층 자연 진행 한계 관측(강제 승리 0, 3층 완주 PASS 허위 표기 금지).
        /// NEC 시드 2026이 3층에 실제 진입해 전투를 오류 없이 수행하되, 최소 시험 정책으로는 3층 보스 완주(F4-N1·27노드)에 도달하지 못하고
        /// 정상 패배함을 사실대로 기록한다. 3층 이후 자연 진행 Bot 완주 검증 책임은 후속 #251·#254·#256에 보존한다.
        /// </summary>
        [Test]
        public void V12_OfficialReplacement_Floor3EntryAndNaturalDefeatBoundary_NecSeed2026()
        {
            var sim = new OfficialCoreSimulator(Official);
            var req = new OfficialSimRequest
            {
                ClassId = "NEC",
                Seed = 2026L,
                Scope = OfficialSimScope.UpToFloor,
                MaxFloor = 3
            };
            var first = sim.Run(req, new MinimalOfficialTestPolicy(skipShopPurchases: false));
            var second = sim.Run(req, new MinimalOfficialTestPolicy(skipShopPurchases: false));

            Assert.IsTrue(OfficialStateComparer.CompareRun(first.FinalRunSnapshot, second.FinalRunSnapshot).IsEquivalent);
            Assert.AreEqual(0, first.IllegalCommandAttempts);
            Assert.AreNotEqual(OfficialSimOutcome.SimulationError, first.Outcome, first.ErrorDetail);
            Assert.AreNotEqual(OfficialSimOutcome.IllegalCommand, first.Outcome, first.EndReason);
            Assert.GreaterOrEqual(first.FloorReached, 3, "3층 실제 진입 확인");
            CollectionAssert.IsSubsetOf(new[] { 1, 2 }, first.ClearedFloors);
            // 최소 시험 정책이 3층 자연 완주(F4-N1, 27노드, [1,2,3])에 미달하면 Defeat를 정상 패배로 기록하며 완주로 위장하지 않는다.
            if (first.Outcome == OfficialSimOutcome.ScopeCompleted)
            {
                Assert.AreEqual(27, first.NodesCompleted);
                Assert.AreEqual("F4-N1", first.FinalNodeId);
                CollectionAssert.AreEqual(new[] { 1, 2, 3 }, first.ClearedFloors);
            }
            else
            {
                Assert.AreEqual(OfficialSimOutcome.Defeat, first.Outcome);
                Assert.AreEqual("HPDepleted", first.EndReason);
                Assert.LessOrEqual(first.FinalHp, 0);
            }
            TestContext.WriteLine($"PM-F02(B) NEC seed=2026 targetF=3 boundary: outcome={first.Outcome} reason={first.EndReason} floor={first.FloorReached} nodes={first.NodesCompleted} next={first.FinalNodeId} cleared=[{string.Join(",", first.ClearedFloors)}]");
        }

        // ---------- Helpers ----------

        private sealed class InterceptingPolicy : IOfficialSimulationPolicy
        {
            private readonly IOfficialSimulationPolicy _inner;
            private readonly Func<OfficialSimState, IReadOnlyList<OfficialSimCommand>, OfficialSimCommand> _intercept;

            public string PolicyId { get; }
            public string PolicyVersion => "test-intercept-1.0";

            public InterceptingPolicy(
                string policyId,
                IOfficialSimulationPolicy inner,
                Func<OfficialSimState, IReadOnlyList<OfficialSimCommand>, OfficialSimCommand> intercept)
            {
                PolicyId = policyId;
                _inner = inner;
                _intercept = intercept;
            }

            public void BeginRun(OfficialSimRunContext context) => _inner.BeginRun(context);
            public void BeginBattle(OfficialSimBattleContext context) => _inner.BeginBattle(context);

            public OfficialSimCommand SelectCommand(OfficialSimState state, IReadOnlyList<OfficialSimCommand> legalCommands)
            {
                var overrideCmd = _intercept(state, legalCommands);
                return overrideCmd ?? _inner.SelectCommand(state, legalCommands);
            }
        }

        private (OfficialRunCheckpointSession Checkpoint, GameDataLoadResult EventData, SimMemoryFileSystem MemFs) OpenShopWithOneCardDeck(
            OfficialCoreSimulator sim,
            int gold)
        {
            var memFs = new SimMemoryFileSystem();
            var store = new OfficialRunCheckpointStore("mem://shop-test", memFs);
            var evData = new GameDataLoadResult();
            var profile = RunStartProfile.FromMeta(MetaSaveDTO.New());
            Assert.AreEqual(OfficialCheckpointStatus.Ok, OfficialRunCheckpointSession.TryStartNew(store, Official, "SIM-SHOP-TEST", 2026, "NEC", profile, out var ck, evData));

            // 공식 2층 상점 노드(F2-N3)로 이동시켜 상점 세션 진입 (시험 전용 경계 설정, 자연 진행 증거 아님)
            var shopSlot = Official.MapSlots.First(s => s.Floor == 2 && string.Equals(s.Kind, "Shop", StringComparison.OrdinalIgnoreCase));
            ck.Run.Floor = shopSlot.Floor;
            ck.Run.StageIndex = shopSlot.Position - 1;
            ck.Run.Gold = gold;
            while (ck.Run.Deck.Count > 1) ck.Run.RemoveCard(ck.Run.Deck[ck.Run.Deck.Count - 1]);
            Assert.AreEqual(1, ck.Run.Deck.Count);

            var enterSt = ck.TryEnterShop(out _);
            Assert.AreEqual(OfficialCheckpointStatus.Ok, enterSt, ck.LastActionStatus);
            return (ck, evData, memFs);
        }

        private (OfficialRunCheckpointSession Checkpoint, GameDataLoadResult EventData) OpenSpecificEventNode(
            OfficialCoreSimulator sim,
            string eventId,
            long seed,
            int floor,
            int node,
            int startHp,
            bool forceIntermediate)
        {
            var memFs = new SimMemoryFileSystem();
            var store = new OfficialRunCheckpointStore("mem://event-test", memFs);
            var evData = new GameDataLoadResult();
            var profile = RunStartProfile.FromMeta(MetaSaveDTO.New());
            Assert.AreEqual(OfficialCheckpointStatus.Ok, OfficialRunCheckpointSession.TryStartNew(store, Official, "SIM-EVT-" + eventId, seed, "NEC", profile, out var ck, evData));

            // 공식 맵에서 해당 층의 실제 이벤트 노드 위치 확인 후 대상 이벤트 고정 진입 (시험 전용 경계 설정)
            int evPos = Enumerable.Range(1, RunMap.NodesPerFloor).First(pos => ck.Run.Map.KindAt(floor, pos) == NodeKind.Event);
            ck.Run.Floor = floor;
            ck.Run.StageIndex = evPos - 1;
            ck.Run.CurrentHp = startHp;
            ck.Run.NodeEventIds[ck.Run.CurrentNodeId] = eventId;
            Assert.AreEqual(OfficialCheckpointStatus.Ok, ck.TryEnterEvent(out _), ck.LastActionStatus);

            if (forceIntermediate)
            {
                // EVT_DARK_WAGER 옵션 1이 중간 선택(AwaitingIntermediate)으로 진입하는 시드를 결정적으로 확인
                for (long s = 1; s <= 100; s++)
                {
                    var fs2 = new SimMemoryFileSystem();
                    var st2 = new OfficialRunCheckpointStore("mem://event-wager", fs2);
                    Assert.AreEqual(OfficialCheckpointStatus.Ok, OfficialRunCheckpointSession.TryStartNew(st2, Official, "SIM-WAGER-" + s, s, "NEC", profile, out var ck2, evData));
                    int evPos2 = Enumerable.Range(1, RunMap.NodesPerFloor).First(pos => ck2.Run.Map.KindAt(floor, pos) == NodeKind.Event);
                    ck2.Run.Floor = floor;
                    ck2.Run.StageIndex = evPos2 - 1;
                    ck2.Run.CurrentHp = startHp;
                    ck2.Run.NodeEventIds[ck2.Run.CurrentNodeId] = eventId;
                    Assert.AreEqual(OfficialCheckpointStatus.Ok, ck2.TryEnterEvent(out _));
                    var req = new OfficialEventRequest { RunId = ck2.Run.RunId, NodeId = ck2.Run.CurrentNodeId, Option = 1 };
                    var resSt = ck2.TrySelectEvent(req, out var evRes);
                    if (resSt == OfficialCheckpointStatus.Ok && evRes != null && evRes.NeedsIntermediateChoice)
                        return (ck2, evData);
                }
                Assert.Fail("EVT_DARK_WAGER AwaitingIntermediate 상태 재현 실패");
            }

            return (ck, evData);
        }

        private static OfficialBattleSessionAdapter PrepareAutoAttackAdapter(OfficialCoreSimulator sim, string classId, string encounterId, int seed)
        {
            var adapter = sim.OpenBattle(new OfficialBattleSimRequest
            {
                ClassId = classId,
                EncounterId = encounterId,
                RunSeed = 4401 + seed,
                BattleSeed = seed
            });
            var pick = new Random(seed);
            var ctx = adapter.Context;
            var pool = Official.Cards.Ids
                .Where(id => id.StartsWith("RD15_C_" + classId + "_NM", StringComparison.Ordinal) || id.StartsWith("RD15_C_G", StringComparison.Ordinal))
                .Where(id => Official.Cards.Get(id).Type == CardType.Monster)
                .OrderBy(id => id, StringComparer.Ordinal)
                .ToArray();

            int allies = 1 + pick.Next(3);
            for (int i = 0; i < allies; i++)
                GiveAndPlay(adapter, pool[pick.Next(pool.Length)]);

            if (pick.Next(2) == 0) GiveAndPlay(adapter, "RD15_C_COM_TR03");
            ctx.Player.Statuses.Apply(StatusType.Shield, 99, ctx);
            Assert.IsTrue(adapter.Session.TryEndTurn());

            foreach (var ally in ctx.Allies.Where(a => !a.IsDead).ToArray())
            {
                if (pick.Next(4) == 0) ally.CurrentHP = 1;
                if (pick.Next(5) == 0) ally.Statuses.Apply(StatusType.Bind, 1, ctx);
                if (pick.Next(6) == 0) ally.BonusAttacksThisTurn += 1;
            }
            foreach (var enemy in ctx.Enemies.Where(e => !e.IsDead).ToArray())
            {
                if (pick.Next(3) == 0) enemy.CurrentHP = Math.Min(enemy.CurrentHP, 1 + pick.Next(5));
                if (pick.Next(5) == 0) enemy.Statuses.Apply(StatusType.Taunt, 1, ctx);
            }
            return adapter;
        }

        private static OfficialBattleSessionAdapter PrepareTwoAttackerBattle(OfficialCoreSimulator sim, int seed)
        {
            var adapter = sim.OpenBattle(new OfficialBattleSimRequest
            {
                ClassId = "NEC",
                EncounterId = "ENC.F1.N1",
                RunSeed = 9000 + seed,
                BattleSeed = seed
            });
            GiveAndPlay(adapter, "RD15_C_NEC_SM01");
            GiveAndPlay(adapter, "RD15_C_NEC_SM01");
            adapter.Context.Player.Statuses.Apply(StatusType.Shield, 99, adapter.Context);
            Assert.IsTrue(adapter.Session.TryEndTurn());
            return adapter;
        }

        private static void GiveAndPlay(OfficialBattleSessionAdapter adapter, string cardId)
        {
            var ctx = adapter.Context;
            var card = ctx.Cards.Get(cardId).CreateCard(ctx.Player.Deck.NextInstanceId());
            if (!ctx.Player.Deck.AddToHand(card)) return;
            ctx.Player.CurrentCrystal = 9;
            var flow = adapter.Session.BeginCard(card.InstanceId);
            if (flow == null) return;
            if (flow.Step == CardInputStep.Enemy)
            {
                var enemy = ctx.Enemies.FirstOrDefault(e => !e.IsDead);
                if (enemy != null) flow.Pick(enemy.UnitId);
            }
            if (flow.Step == CardInputStep.Confirm && flow.Ready) adapter.Session.TryPlay(flow);
        }

        private static void TriggerCoreEmergencyStop(BattleContext ctx)
        {
            BattleAction loop = null;
            loop = new EffectAction(BattleActionType.Trigger, "TestInfiniteTrigger", c => c.Queue.EnqueueTrigger(loop));
            ctx.Queue.EnqueueMain(loop);
            ctx.Queue.Process();
            ctx.EvaluateOutcome();
        }

        private static string[] NormalizeEvents(RecordingBattleEventSink sink) =>
            sink.SnapshotBatches()
                .SelectMany(b => b.Events)
                .Select(e => Regex.Replace(
                    string.Join(" ", e.Sequence, e.CauseSequence, e.Kind, e.Source, e.ActorEntityId, e.TargetEntityId, e.DeltaValue, e.AfterValue, e.DetailCode, e.ResolutionReason),
                    "BATTLE-[0-9a-f]{32}", "BATTLE"))
                .ToArray();
    }
}
