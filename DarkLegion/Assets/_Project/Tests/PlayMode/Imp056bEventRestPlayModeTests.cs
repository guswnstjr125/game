using System;
using System.Collections;
using System.Linq;
using DarkLegion.Core;
using NUnit.Framework;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.TestTools;

namespace DarkLegion.Tests.PlayMode
{
    /// <summary>IMP-056B (#244): 이벤트·휴식 화면의 표시와 입력 (RC-UI24·RC-UI25).</summary>
    [Category("IMP_056B")]
    public sealed class Imp056bEventRestPlayModeTests : RunScreenPlayModeBase
    {
        static string Focused => EventSystem.current.currentSelectedGameObject == null ? null : EventSystem.current.currentSelectedGameObject.name;

        IEnumerator BeforeNode(NodeKind kind, int floor = 1)
        {
            yield return StartRun();
            yield return AdvanceTo(v => v.Screen == RunScreen.Map && v.Run.Floor == floor && v.Run.NodeKind == kind);
        }

        IEnumerator Open(string id, Action<RunState> prepare = null)
        {
            Run.NodeEventIds[Run.CurrentNodeId] = id;
            prepare?.Invoke(Run);
            Redraw();
            yield return Press("Node_" + View.Run.Node);
            Assert.AreEqual((RunScreen.Event, id), (View.Screen, View.EventScreen.EventId));
            AssertTextFits();
        }

        [UnityTest]
        public IEnumerator EveryEvent_ShowsItsOfficialTexts_AndFinishesWithKeys([Values(
            "EVT_DEVIL_PACT", "EVT_BLOOD_ALTAR", "EVT_CURSED_CHEST", "EVT_SOUL_PRISON",
            "EVT_WANDER_MERCHANT", "EVT_FORGOTTEN_SHRINE", "EVT_DARK_WAGER", "EVT_GRAVE_WHISPER")] string id)
        {
            int floor = id == "EVT_DARK_WAGER" ? 2 : id == "EVT_GRAVE_WHISPER" ? 3 : 1;
            yield return BeforeNode(NodeKind.Event, floor);
            yield return Open(id, r => { r.Gold = 50; r.CurrentHp = 40; });
            Assert.AreEqual(3, Buttons("EventOption_").Length);
            Assert.IsTrue(Buttons("EventOption_").All(b => b.interactable));
            Assert.IsFalse(Named("EventConfirm").interactable);
            string node = View.Run.NodeId;

            yield return Tap(Key.Digit1);
            yield return Tap(Key.Escape);
            Assert.IsNull(Named("ResumeGame"), "첫 Esc는 선택만 푼다");
            Assert.IsFalse(Named("EventConfirm").interactable);
            yield return Tap(Key.Digit1);
            Assert.AreEqual("EventOption_1", Focused);
            yield return Tap(Key.Enter);
            for (int guard = 0; guard < 6 && !View.NodeEffectConfirmed; guard++)
            {
                if (View.Screen == RunScreen.Battle)
                {
                    KillEnemies();
                    yield return null;
                    yield return Settle();
                    Assert.AreEqual(RunScreen.Reward, View.Screen);
                    Assert.IsTrue(HasText("특수 전투 승리") && HasText("골드 +") && HasText("(최대 3)"));
                }
                AssertTextFits();
                yield return Tap(Key.Digit2);
                AssertTextFits();
                yield return Tap(Key.Enter);
            }
            Assert.IsTrue(View.NodeEffectConfirmed);
            AssertTextFits();
            Assert.AreEqual("NodeContinue", Focused);
            yield return Tap(Key.Enter);
            Assert.AreEqual(RunScreen.Map, View.Screen);
            Assert.AreNotEqual(node, View.Run.NodeId);
        }

        [UnityTest]
        public IEnumerator BloodAltar_Hp8_AsksWithCancelFocused_AndCancelChangesNothing()
        {
            yield return BeforeNode(NodeKind.Event);
            yield return Open("EVT_BLOOD_ALTAR", r => r.CurrentHp = 8);
            int buffs = View.Run.NodeBuffs.Count;
            Assert.IsTrue(HasText("선택 시 HP 0 즉시 패배") && HasText("공개된 버프: "));
            yield return Tap(Key.Digit1);
            yield return Tap(Key.Enter);
            Assert.AreEqual("ConfirmCancel", Focused);
            AssertTextFits();
            yield return Tap(Key.Enter);
            Assert.IsNull(Named("ConfirmAccept"));
            Assert.AreEqual((RunScreen.Event, 8, buffs), (View.Screen, View.Run.Hp, View.Run.NodeBuffs.Count));
            yield return Tap(Key.Enter);
            Assert.AreEqual("ConfirmCancel", Focused, "취소한 뒤 다시 고를 수 있다");
            var accept = Named("ConfirmAccept");
            accept.onClick.Invoke();
            accept.onClick.Invoke();
            yield return Settle();
            Assert.AreEqual(RunScreen.Result, View.Screen);
        }

        [UnityTest]
        public IEnumerator BloodAltar_Hp7_IsDisabledWithTheReason()
        {
            yield return BeforeNode(NodeKind.Event);
            yield return Open("EVT_BLOOD_ALTAR", r => r.CurrentHp = 7);
            Assert.IsFalse(Named("EventOption_1").interactable);
            Assert.IsTrue(HasText("고를 수 없음: HP 8 이상 필요."));
            yield return Tap(Key.Digit1);
            Assert.IsFalse(Named("EventConfirm").interactable);
        }

        [UnityTest]
        public IEnumerator Shrine_RemovesTheChosenRunCard_AndTheListCanBeCancelled()
        {
            yield return BeforeNode(NodeKind.Event);
            yield return Open("EVT_FORGOTTEN_SHRINE");
            var deck = View.Run.Deck;
            int gold = View.Run.Gold;
            yield return Tap(Key.Digit2);
            yield return Tap(Key.Enter);
            CollectionAssert.AreEquivalent(deck.Select(c => "Card_" + c.InstanceId), Buttons("Card_").Select(b => b.name));
            yield return Tap(Key.Escape);
            Assert.AreEqual(deck.Count, View.Run.Deck.Count);
            yield return Tap(Key.Enter);
            Named("Card_" + deck[3].InstanceId).onClick.Invoke();
            yield return Tap(Key.Enter);
            Assert.AreEqual((deck.Count - 1, gold + 15), (View.Run.Deck.Count, View.Run.Gold));
            Assert.IsFalse(View.Run.Deck.Any(c => c.InstanceId == deck[3].InstanceId));
            Assert.IsTrue(HasText("제거한 카드: ") && HasText("골드 +15"));
        }

        [UnityTest]
        public IEnumerator CardStep_EscapeGoesBackToTheOptions()
        {
            yield return BeforeNode(NodeKind.Event);
            yield return Open("EVT_WANDER_MERCHANT", r => r.Gold = 50);
            yield return Tap(Key.Digit1);
            yield return Tap(Key.Enter);
            Assert.AreEqual(3, Buttons("EventCard_").Length);
            AssertTextFits();
            yield return Tap(Key.Escape);
            Assert.IsNull(Named("ResumeGame"));
            Assert.AreEqual((RunEventStep.Options, 50), (View.EventScreen.Step, View.Run.Gold));
        }

        [UnityTest]
        public IEnumerator Rest_HealsWithKeys_AndShowsTheActualAmount()
        {
            yield return BeforeNode(NodeKind.Rest);
            Run.CurrentHp = Run.MaxHp - 5;
            Redraw();
            yield return Press("Node_" + View.Run.Node);
            Assert.AreEqual(RunScreen.Rest, View.Screen);
            AssertTextFits();
            Assert.IsTrue(HasText("HP +5\n요청량 24"));
            Assert.IsFalse(Named("Rest_3").interactable);
            Assert.IsTrue(HasText("정화할 디버프 없음"));
            Assert.IsNull(Named("Continue"), "'계속'만 있는 휴식은 없다");
            yield return Tap(Key.Digit1);
            yield return Tap(Key.Enter);
            Assert.AreEqual(View.Run.MaxHp, View.Run.Hp);
            Assert.IsTrue(HasText("휴식 결과") && HasText("HP +5"));
            yield return Tap(Key.Enter);
            Assert.AreNotEqual(RunScreen.Rest, View.Screen);
        }

        [UnityTest]
        public IEnumerator Rest_BuffPage_PicksOneOfThree_ThenShowsItsLength()
        {
            yield return BeforeNode(NodeKind.Rest);
            Run.CurrentHp = Run.MaxHp;
            Redraw();
            yield return Press("Node_" + View.Run.Node);
            Assert.IsFalse(Named("Rest_1").interactable);
            Assert.IsTrue(HasText("HP가 가득함"));
            yield return Tap(Key.Digit2);
            yield return Tap(Key.Enter);
            Assert.IsTrue(HasText("기간은 얻은 뒤 공개"));
            AssertTextFits();
            yield return Tap(Key.Escape);
            Assert.IsTrue(HasText("한 가지만"), "Esc는 기능 고르기로 돌아간다");
            yield return Tap(Key.Digit2);
            yield return Tap(Key.Enter);
            string buff = View.Rest.BuffCandidates[2].Id;
            yield return Tap(Key.Digit3);
            yield return Tap(Key.Enter);
            Assert.AreEqual(buff, View.Run.NodeBuffs.Last().DefinitionId);
            Assert.IsTrue(HasText("얻은 노드 버프: ") && HasText("남은 전투 노드 " + View.Run.NodeBuffs.Last().RemainingNodes));
            AssertTextFits();
        }

        [UnityTest]
        public IEnumerator Rest_PurifiesTheOnlyDebuffDirectly_AndKeysAreBlockedWhilePaused()
        {
            yield return BeforeNode(NodeKind.Rest);
            Assert.IsTrue(RunPersistentEffects.TryAcquireFloorDebuffFromEvent(Run, SchemaInvariants.CrusadePressureId, "QA", out _, out _));
            Redraw();
            yield return Press("Node_" + View.Run.Node);
            AssertTextFits();
            yield return Tap(Key.Escape);
            Assert.NotNull(Named("ResumeGame"));
            yield return Tap(Key.Digit3);
            yield return Press("ResumeGame");
            Assert.IsFalse(Named("RestConfirm").interactable, "일시정지 중 고르기는 무시된다");
            yield return Tap(Key.Digit3);
            yield return Tap(Key.Enter);
            Assert.AreEqual(0, View.Run.FloorDebuffs.Count);
            Assert.IsTrue(HasText("정화한 층 디버프: "));
        }
    }
}
