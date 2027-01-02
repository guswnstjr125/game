using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using DarkLegion.Core;
using NUnit.Framework;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.TestTools;

namespace DarkLegion.Tests.PlayMode
{
    /// <summary>IMP-056A (#243): 보상·상점 화면의 표시와 입력 (RC-UI22·RC-UI23).</summary>
    [Category("IMP_056A")]
    public sealed class Imp056aRewardShopPlayModeTests : RunScreenPlayModeBase
    {
        string RunFile => Path.Combine(_dir, OfficialRunCheckpointStore.FileName);

        IEnumerator OpenShop(int floor = 2)
        {
            yield return StartRun();
            yield return AdvanceTo(v => v.Screen == RunScreen.Shop && v.Run.Floor == floor);
        }

        [UnityTest]
        public IEnumerator Reward_NumberThenEnter_TakesThatCardOnce()
        {
            yield return EnterBattle();
            KillEnemies();
            yield return null;
            yield return Settle();
            Assert.AreEqual(RunScreen.Reward, View.Screen);
            AssertTextFits();
            Assert.IsTrue(HasText("골드 +8") && HasText("(최대 3)"));
            Assert.IsFalse(Named("RewardConfirm").interactable, "고르기 전에는 확정할 수 없다");
            string card = View.Reward.CardChoices[1];
            yield return Tap(Key.Digit1);
            yield return Tap(Key.Digit2);
            Assert.IsTrue(Named("RewardConfirm").interactable);
            AssertTextFits();
            int writes = _files.RunWrites;
            yield return Tap(Key.Enter);
            Assert.AreEqual((RunScreen.Map, 2, 11), (View.Screen, View.Run.Node, View.Run.Deck.Count));
            Assert.AreEqual(card, View.Run.Deck.Last().CardId);
            Assert.AreEqual(2, _files.RunWrites - writes, "보상 확정과 노드 완료 저장 한 번씩");
        }

        /// <summary>정예 보상은 카드 선택 또는 공식 건너뛰기 전에는 확정되지 않고, 미보유 일반 유물을 한 번만 자동 지급한 뒤 다음 노드로 간다.</summary>
        [UnityTest]
        public IEnumerator EliteReward_BlocksConfirmUntilCardChosenOrSkipped_ThenGrantsRelicOnceAndAdvances()
        {
            yield return StartRun();
            yield return AdvanceTo(v => v.Screen == RunScreen.Reward && v.Run.NodeKind == NodeKind.Elite);
            Assert.AreEqual(NodeKind.Elite, View.Run.NodeKind);
            Assert.AreEqual(3, View.Reward.CardChoices.Count, "정예 카드 후보는 서로 다른 3장이다");
            Assert.AreEqual(3, View.Reward.CardChoices.Distinct().Count());
            Assert.NotNull(Named("RewardCard_1"));
            Assert.NotNull(Named("RewardCard_2"));
            Assert.NotNull(Named("RewardCard_3"));
            Assert.IsFalse(string.IsNullOrEmpty(View.Reward.RelicOfferId), "정예 승리 보상은 공식 유물 후보를 만든다");
            Assert.IsTrue(View.Reward.CanSkipCard, "정예 카드 보상은 공식 건너뛰기를 허용한다");
            const BindingFlags any = BindingFlags.Static | BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
            var official = (OfficialProductCatalog)ControllerType.GetProperty("Official", any).GetValue(_controller);
            Assert.IsTrue(official.Relics.TryGet(View.Reward.RelicOfferId, out var relicDef), "정예 유물 정의를 공식 카탈로그에서 읽는다");
            Assert.AreEqual(RelicCategory.Normal, relicDef.Category, "정예 유물은 일반 유물이다");
            Assert.NotNull(Named("RewardRelic"));
            Assert.NotNull(Named("RewardSkip"));
            Assert.IsFalse(Named("RewardConfirm").interactable, "카드를 고르거나 건너뛰기 전에는 확정할 수 없다");
            Named("RewardConfirm").onClick.Invoke();
            yield return Settle();
            Assert.AreEqual(RunScreen.Reward, View.Screen, "확정 전에는 보상 화면에 남는다");
            CollectionAssert.DoesNotContain(View.Run.Relics, View.Reward.RelicOfferId);

            string relic = View.Reward.RelicOfferId;
            int relicsBefore = View.Run.Relics.Count;
            int nodeBefore = View.Run.Node;
            int deckBefore = View.Run.Deck.Count;
            yield return Tap(Key.S);
            Assert.IsTrue(Named("RewardConfirm").interactable);
            yield return Press("RewardConfirm");
            Assert.AreEqual(RunScreen.Map, View.Screen);
            CollectionAssert.Contains(View.Run.Relics, relic);
            Assert.AreEqual(relicsBefore + 1, View.Run.Relics.Count);
            Assert.AreEqual(deckBefore, View.Run.Deck.Count, "건너뛰기는 덱에 카드를 더하지 않는다");
            Assert.AreEqual(nodeBefore + 1, View.Run.Node);
            Assert.IsFalse(Session.ConfirmReward(null), "같은 보상은 다시 확정되지 않는다");
            Assert.AreEqual(relicsBefore + 1, View.Run.Relics.Count);
        }

        [UnityTest]
        public IEnumerator Reward_SkipKey_ThenEnter_LeavesTheDeckAlone()
        {
            yield return StartRun();
            yield return AdvanceTo(v => v.Screen == RunScreen.Reward);
            yield return Tap(Key.S);
            Assert.AreEqual("RewardSkip", EventSystem.current.currentSelectedGameObject.name);
            yield return Tap(Key.Enter);
            Assert.AreEqual((RunScreen.Map, 10), (View.Screen, View.Run.Deck.Count));
        }

        [UnityTest]
        public IEnumerator ThirdBossReward_HasNoSkip()
        {
            yield return StartRun();
            yield return AdvanceTo(v => v.Screen == RunScreen.Reward && v.Reward != null && v.Reward.IsTopReward);
            Assert.IsNull(Named("RewardSkip"));
            Assert.IsTrue(HasText("반드시 1장 선택"));
            AssertTextFits();
            yield return Tap(Key.S);
            Assert.IsFalse(Named("RewardConfirm").interactable);
        }

        [UnityTest]
        public IEnumerator Shop_SelectsAndBuys_WithNumberAndEnter_ThenShowsSoldOut()
        {
            yield return OpenShop();
            AssertTextFits();
            Assert.AreEqual(5, Buttons("ShopSlot_").Length);
            int gold = View.Run.Gold, buffs = View.Run.NodeBuffs.Count;
            yield return Tap(Key.Digit5);
            Assert.IsTrue(HasText("구매  25 골드"));
            yield return Tap(Key.Escape);
            Assert.IsNull(Named("ResumeGame"), "첫 Esc는 선택만 푼다");
            Assert.IsFalse(Named("ShopBuy").interactable);
            yield return Tap(Key.Digit5);
            yield return Tap(Key.Enter);
            Assert.AreEqual((gold - 25, buffs + 1), (View.Run.Gold, View.Run.NodeBuffs.Count));
            Assert.IsTrue(HasText("판매 완료"));
            Assert.IsFalse(Named("ShopSlot_5").interactable);
            AssertTextFits();
        }

        [UnityTest]
        public IEnumerator Shop_RemovalListsTheWholeOfficialDeck()
        {
            yield return OpenShop();
            var deck = View.Run.Deck;
            Assert.IsTrue(HasText("남은 횟수 2/2"));
            yield return Tap(Key.X);
            CollectionAssert.AreEquivalent(deck.Select(c => "Card_" + c.InstanceId), Buttons("Card_").Select(b => b.name));
            AssertTextFits();
            Named("Card_" + deck[0].InstanceId).onClick.Invoke();
            yield return Tap(Key.Enter);
            Assert.AreEqual(deck.Count - 1, View.Run.Deck.Count);
            Assert.IsTrue(Named("ShopRemove").interactable, "방문당 2회 한도이므로 1회 제거 후 1회 남는다");
            Assert.IsTrue(HasText("남은 횟수 1/2"));
            AssertTextFits();

            yield return Tap(Key.X);
            Named("Card_" + View.Run.Deck[0].InstanceId).onClick.Invoke();
            yield return Tap(Key.Enter);
            Assert.AreEqual(deck.Count - 2, View.Run.Deck.Count);
            Assert.IsFalse(Named("ShopRemove").interactable);
            yield return Tap(Key.X);
            Assert.IsNull(Named("CardsClose"), "한도를 쓴 뒤에는 열리지 않는다");
        }

        [UnityTest]
        public IEnumerator Shop_LastCardRemoval_AsksFirst_AndCancelIsTheDefault()
        {
            yield return OpenShop();
            foreach (var card in Run.Deck.Skip(1).ToList()) Run.RemoveCard(card);
            Redraw();
            yield return null;
            string saved = File.ReadAllText(RunFile);
            int id = View.Run.Deck.Single().InstanceId;
            yield return Tap(Key.X);
            Named("Card_" + id).onClick.Invoke();
            yield return Tap(Key.Enter);
            Assert.IsTrue(HasText("패배합니다"));
            Assert.AreEqual("ConfirmCancel", EventSystem.current.currentSelectedGameObject.name);
            yield return Tap(Key.Enter);
            Assert.IsNull(Named("ConfirmAccept"));
            Assert.AreEqual((1, saved), (View.Run.Deck.Count, File.ReadAllText(RunFile)));

            yield return Tap(Key.X);
            Named("Card_" + id).onClick.Invoke();
            yield return Tap(Key.Enter);
            yield return Press("ConfirmAccept");
            Assert.AreEqual(RunScreen.Result, View.Screen);
        }

        [UnityTest]
        public IEnumerator Shop_WhilePaused_IgnoresShopKeys()
        {
            yield return OpenShop();
            string saved = File.ReadAllText(RunFile);
            yield return Tap(Key.Escape);
            Assert.NotNull(Named("ResumeGame"));
            foreach (var key in new[] { Key.Digit1, Key.X, Key.R }) yield return Tap(key);
            Assert.IsNull(Named("CardsClose"));
            Assert.IsFalse(Named("ShopBuy").interactable);
            Assert.AreEqual(saved, File.ReadAllText(RunFile));
        }

        [UnityTest]
        public IEnumerator Shop_LeaveAsksOnlyWhenSomethingIsAffordable()
        {
            yield return OpenShop();
            yield return Press("ShopLeave");
            Assert.NotNull(Named("ConfirmAccept"));
            yield return Tap(Key.Escape);
            Assert.AreEqual(RunScreen.Shop, View.Screen);
            Run.Gold = 10;
            Redraw();
            yield return null;
            Assert.IsTrue(HasText("골드 · 부족"));
            yield return Press("ShopLeave");
            Assert.AreEqual((RunScreen.Map, 7), (View.Screen, View.Run.Node));
        }

        [UnityTest]
        public IEnumerator Shop_FailedSave_StopsInput_AndRetryPaysOnce()
        {
            yield return OpenShop();
            int gold = View.Run.Gold;
            yield return Tap(Key.Digit5);
            _files.Fail = true;
            // 저장 실패를 알리는 로그만 허용한다. 재시도부터는 다시 오류 로그를 실패로 본다.
            LogAssert.ignoreFailingMessages = true;
            yield return Tap(Key.Enter);
            LogAssert.ignoreFailingMessages = false;
            Assert.NotNull(View.Error);
            Assert.IsNull(View.ShopSlots);
            _files.Fail = false;
            Assert.IsTrue(Session.Retry());
            Redraw();
            yield return null;
            Assert.AreEqual(gold - 25, View.Run.Gold);
        }

        /// <summary>진열될 수 있는 모든 카드의 설명이 칸에 들어가고, 모든 공식 카드의 툴팁이 넘치지 않는다 (F14).</summary>
        [UnityTest]
        public IEnumerator EveryOfficialDescription_FitsItsTileAndTip()
        {
            yield return OpenShop();
            const BindingFlags any = BindingFlags.Static | BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
            var tileType = ControllerType.Assembly.GetType("DarkLegion.UI.ChoiceTile");
            var official = (OfficialProductCatalog)ControllerType.GetProperty("Official", any).GetValue(_controller);
            var display = (UiDisplayText)ControllerType.GetProperty("Display", any).GetValue(_controller);
            var root = new GameObject("Probe", typeof(RectTransform));
            root.transform.SetParent(GameObject.Find("ScreenCanvas").transform, false);
            var misfits = new List<string>();

            void Tile(string id, float width, float height)
            {
                string text = (string)tileType.GetMethod("CardBody", any).Invoke(null, new object[] { _controller, id });
                var tile = (Component)tileType.GetMethod("Draw", any).Invoke(null, new object[] { root.transform, "Probe", display.NameOf(id), text, "35 골드", 0f, 0f, width, height, false, true, (Action)(() => { }), null });
                Check(id + "@" + width, tile);
                UnityEngine.Object.DestroyImmediate(tile.gameObject);
            }
            void Check(string id, Component scope)
            {
                foreach (var label in scope.GetComponentsInChildren<TMP_Text>())
                {
                    label.ForceMeshUpdate();
                    if (label.isTextOverflowing) misfits.Add(id + " " + label.name);
                }
            }

            foreach (var card in official.RewardCards.All.Where(c => c.Scope == RewardCardScope.CommonObtainable || c.Scope == RewardCardScope.ClassObtainable))
            {
                if (card.OwnerClass == "COM") Tile(card.Id, 356f, 440f);
                Tile(card.Id, 550f, 400f);
            }
            // 시작 스킬도 보상 후보다. 칸에 다 들어가지 않으면 말줄임과 전체 설명 툴팁이 함께 있어야 한다 (#390에서 발견).
            foreach (var card in official.RewardCards.All.Where(c => c.Scope == RewardCardScope.ClassStartSkill))
            {
                string text = (string)tileType.GetMethod("CardBody", any).Invoke(null, new object[] { _controller, card.Id });
                var tile = (Component)tileType.GetMethod("Draw", any).Invoke(null, new object[] { root.transform, "Probe", display.NameOf(card.Id), text, "1", 0f, 0f, 550f, 400f, false, true, (Action)(() => { }), null });
                tileType.GetMethod("FitCard", any).Invoke(null, new object[] { _controller, tile, card.Id });
                var body = tile.GetComponentsInChildren<TMP_Text>().First(t => t.name == "TileBody");
                body.ForceMeshUpdate();
                if (body.isTextOverflowing && (body.overflowMode != TextOverflowModes.Ellipsis || tile.GetComponents<MonoBehaviour>().All(m => m.GetType().Name != "HoverTip"))) misfits.Add(card.Id + " 잘림");
                UnityEngine.Object.DestroyImmediate(tile.gameObject);
            }
            foreach (var top in OfficialTopCardIds.Nec.Concat(OfficialTopCardIds.Ele).Concat(OfficialTopCardIds.Bea).Concat(OfficialTopCardIds.Hol)) Tile(top, 550f, 400f);

            var target = new GameObject("TipTarget", typeof(RectTransform));
            target.transform.SetParent(root.transform, false);
            foreach (string id in official.Cards.Ids)
            {
                ControllerType.GetMethod("Tip", any).Invoke(_controller, new object[] { target, display.NameOf(id), display.CardDescription(id) });
                var tip = target.GetComponents<MonoBehaviour>().Last();
                tip.GetType().GetMethod("OnSelect").Invoke(tip, new object[] { null });
                Check("tip " + id, GameObject.Find("Tip").transform);
                UnityEngine.Object.DestroyImmediate(tip);
            }
            UnityEngine.Object.DestroyImmediate(root);
            Assert.IsEmpty(misfits, string.Join(", ", misfits));
        }
    }
}
