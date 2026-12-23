using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using TMPro;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;
using DarkLegion.Core;

namespace DarkLegion.Tests.PlayMode
{
    /// <summary>
    /// 2차 MVP UI 연결 1단계: 타이틀 모드 선택 → 클래스 선택 → 5층 45노드 맵 → 저장·이어하기.
    /// 저장 경로는 임시 폴더로 격리한다. 전투 규칙은 EditMode와 기존 PlayMode가 본다.
    /// </summary>
    public sealed class FiveFloorRunPlayModeTests
    {
        GameObject _root;
        Component _view;
        string _saveDirectory;

        IEnumerator OpenTitle()
        {
            var type = Type.GetType("DarkLegion.UI.RunMapView, Assembly-CSharp");
            Assert.NotNull(type);
            _root = new GameObject("RunMap");
            _view = _root.AddComponent(type);
            type.GetProperty("SaveDirectory").SetValue(_view, _saveDirectory);
            yield return null;
            yield return null;
        }

        [SetUp]
        public void SetUp()
        {
            _saveDirectory = System.IO.Path.Combine(Application.temporaryCachePath, Guid.NewGuid().ToString("N"));
        }

        [TearDown]
        public void TearDown()
        {
            foreach (var name in new[] { "BattleScreen", "EventScreen", "RestScreen", "ShopScreen", "CardPick", "MapCanvas", "BattleCanvas", "EventCanvas", "RestCanvas", "ShopCanvas", "CardPickCanvas", "EventSystem" })
            {
                var go = GameObject.Find(name);
                if (go != null) UnityEngine.Object.DestroyImmediate(go);
            }
            if (_root != null) UnityEngine.Object.DestroyImmediate(_root);
            if (System.IO.Directory.Exists(_saveDirectory)) System.IO.Directory.Delete(_saveDirectory, true);
        }

        RunMapSession Map => (RunMapSession)_view.GetType().GetField("_map", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(_view);

        static Button[] Buttons => UnityEngine.Object.FindObjectsByType<Button>(FindObjectsSortMode.None);

        static string TextOf(Button b) => b.GetComponentInChildren<TMP_Text>().text;

        IEnumerator Press(Func<Button, bool> match, string what)
        {
            var button = Buttons.FirstOrDefault(match);
            Assert.NotNull(button, what + " 버튼이 없습니다");
            Assert.IsTrue(button.interactable, what + " 버튼이 비활성입니다");
            button.onClick.Invoke();
            yield return null;
            yield return null;
        }

        static Button Named(string name) => Buttons.FirstOrDefault(b => b.name == name);

        static bool Active(string name)
        {
            var go = GameObject.Find(name);
            return go != null && go.activeInHierarchy;
        }

        [Test]
        public void EditorQaFlag_UsesDedicatedDirectory()
        {
            var type = Type.GetType("DarkLegion.UI.RunMapView, Assembly-CSharp");
            Assert.NotNull(type);
            var resolve = type.GetMethod("EditorQaSaveDirectory");
            Assert.IsNull(resolve.Invoke(null, new object[] { Array.Empty<string>() }));
            var path = (string)resolve.Invoke(null, new object[] { new[] { "-darkLegionQa" } });
            Assert.AreEqual(System.IO.Path.GetFullPath(System.IO.Path.Combine(System.IO.Path.GetTempPath(), "DarkLegion-QA-45", "6cb99920")), path);
            Assert.AreNotEqual(System.IO.Path.Combine(Application.persistentDataPath, "SaveData"), path);
            Assert.IsTrue(System.IO.Directory.Exists(path));
        }

        [UnityTest]
        public IEnumerator RevivePicker_KeepsCancelOutsideScrollableTargets()
        {
            var meta = MetaSaveDTO.New();
            meta.TutorialDone = true;
            Assert.IsTrue(new SaveFileStore(_saveDirectory).SaveMeta(meta));
            yield return OpenTitle();
            yield return Press(b => b.name == "NewGameFive", "5층 모드");
            yield return Press(b => b.name == "Class_NEC", "강령술사");
            yield return Press(b => TextOf(b).StartsWith("F1-N1"), "첫 전투");
            var view = GameObject.Find("BattleScreen").GetComponents<Component>()
                .Single(c => c.GetType().Name == "BattleScreenView");
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            var session = (BattleScreenSession)view.GetType().GetField("_session", flags).GetValue(view);
            var ctx = session.Context;
            var deck = ctx.Player.Deck;
            deck.DiscardHand();
            var prayer = ctx.Cards.Get("HOL_SKL_004").CreateCard(deck.NextInstanceId(), false);
            deck.PlaceOnTop(new[] { prayer });
            deck.Draw(1);
            ctx.Player.CurrentCrystal = 3;
            var open = view.GetType().GetMethod("OpenRevivePicker", flags);
            var fallen = new System.Collections.Generic.List<RuntimeMonster>();
            foreach (int count in new[] { 0, 1, 6, 7, 10 })
            {
                while (fallen.Count < count)
                {
                    var card = ctx.Cards.Get("NEU_MON_003").CreateCard(deck.NextInstanceId(), false);
                    Assert.IsTrue(deck.AddToHand(card));
                    ctx.Player.CurrentCrystal += card.Cost;
                    Assert.AreEqual(PlayResult.Ok, ctx.PlayCard(card, null, SlotPosition.Front));
                    var ally = ctx.Allies.Single(a => ReferenceEquals(a.SourceCard, card));
                    Assert.IsTrue(ally.EntityId.HasValue);
                    ctx.ExecuteJudgment(new JudgmentInputRecord("RevivePickerFixtureDamage", ally.EntityId),
                        c => c.Queue.EnqueueMain(new DamageAction
                        {
                            Source = c.Player,
                            Target = ally,
                            BaseDamage = 999,
                            IgnoreDefense = true,
                            IgnoreShield = true
                        }), JudgmentInputKind.System);
                    Assert.IsTrue(ctx.CanReviveAlly(ally));
                    fallen.Add(ally);
                }
                CollectionAssert.AreEqual(fallen.Select(a => a.SourceCard).ToArray(), ctx.ReviveCandidates());
                open.Invoke(view, new object[] { prayer.InstanceId });
                yield return null;
                var scroll = UnityEngine.Object.FindObjectsByType<ScrollRect>(FindObjectsSortMode.None)
                    .SingleOrDefault(x => x.name == "ReviveTargets");
                if (count == 0)
                {
                    Assert.IsNull(scroll);
                    continue;
                }

                Assert.NotNull(scroll);
                Assert.NotNull(scroll.viewport.GetComponent<RectMask2D>());
                Assert.AreEqual(count, scroll.content.childCount);
                var cancel = Named("Cancel");
                Assert.NotNull(cancel);
                Assert.IsFalse(cancel.transform.IsChildOf(scroll.transform));
                Assert.Less(((RectTransform)cancel.transform).anchoredPosition.y + 20,
                    ((RectTransform)scroll.transform).anchoredPosition.y - scroll.viewport.rect.height / 2);
                var last = scroll.content.GetChild(count - 1).GetComponent<Button>();
                StringAssert.Contains("최대 HP 11", TextOf(last));
                StringAssert.Contains("부활 HP 6", TextOf(last));
                var target = fallen[count - 1];
                Assert.AreEqual("ReviveTarget_" + target.SourceCard.InstanceId, last.name);
                var alliesBefore = ctx.Allies.ToArray();
                var handBefore = deck.Hand.ToArray();
                var discardBefore = deck.DiscardPile.ToArray();
                var exhaustBefore = deck.ExhaustPile.ToArray();
                var graveyardBefore = ctx.Graveyard.ToArray();
                cancel.onClick.Invoke();
                yield return null;
                Assert.IsNull(Named("Cancel"));
                Assert.AreEqual(3, ctx.Player.CurrentCrystal);
                CollectionAssert.AreEqual(alliesBefore, ctx.Allies);
                CollectionAssert.AreEqual(handBefore, deck.Hand);
                CollectionAssert.AreEqual(discardBefore, deck.DiscardPile);
                CollectionAssert.AreEqual(exhaustBefore, deck.ExhaustPile);
                CollectionAssert.AreEqual(graveyardBefore, ctx.Graveyard);
                CollectionAssert.AreEqual(fallen.Select(a => a.SourceCard).ToArray(), ctx.ReviveCandidates());

                if (count == 10)
                {
                    open.Invoke(view, new object[] { prayer.InstanceId });
                    yield return null;
                    scroll = UnityEngine.Object.FindObjectsByType<ScrollRect>(FindObjectsSortMode.None)
                        .Single(x => x.name == "ReviveTargets");
                    last = scroll.content.GetChild(count - 1).GetComponent<Button>();
                    Assert.AreEqual("ReviveTarget_" + target.SourceCard.InstanceId, last.name);
                    scroll.verticalNormalizedPosition = 0;
                    yield return null;
                    var pos = scroll.viewport.InverseTransformPoint(last.transform.position);
                    Assert.IsTrue(scroll.viewport.rect.Contains(new Vector2(pos.x, pos.y)));
                    last.onClick.Invoke();
                    var revived = ctx.Allies.Single(a => ReferenceEquals(a.SourceCard, target.SourceCard));
                    Assert.AreNotSame(target, revived);
                    Assert.IsTrue(revived.EntityId.HasValue);
                    Assert.AreNotEqual(target.EntityId, revived.EntityId);
                    Assert.IsTrue(ctx.Field.PositionOf(revived).HasValue);
                    Assert.AreEqual(CardZone.OnField, target.SourceCard.Zone);
                    Assert.AreEqual(11, revived.CurrentHP);
                    Assert.AreEqual(2, ctx.Player.CurrentCrystal);
                    CollectionAssert.Contains(deck.ExhaustPile, prayer);
                }
                yield return null;
            }
        }

        [UnityTest]
        public IEnumerator Title_OffersBothModes_AndFiveFloorShowsLockedClassesWithCondition()
        {
            yield return OpenTitle();
            Assert.NotNull(Named("NewGame"), "2층 모드 버튼");
            Assert.NotNull(Named("NewGameFive"), "5층 모드 버튼");
            yield return Press(b => b.name == "NewGameFive", "5층 모드");
            Assert.IsTrue(Active("ClassSelect"));
            Assert.IsTrue(Named("Class_NEC").interactable);
            foreach (var locked in new[] { "Class_ELE", "Class_BEA", "Class_HOL", "Class_NEU" })
                Assert.IsFalse(Named(locked).interactable, locked);
            StringAssert.Contains("해금 조건: 2층 클리어 0/1", TextOf(Named("Class_BEA")));
            StringAssert.Contains("영혼 80", TextOf(Named("Class_ELE")));

            yield return Press(b => b.name == "ClassBack", "뒤로");
            Assert.IsFalse(Active("ClassSelect"));
            Assert.NotNull(Named("NewGameFive"));
        }

        [UnityTest]
        public IEnumerator FiveFloor_NewRunWithUnlockedClass_AppliesLoadoutShows45NodesAndSavesVersionTwo()
        {
            var seed = new SaveFileStore(_saveDirectory);
            var meta = MetaSaveDTO.New();
            meta.UnlockedClasses.AddRange(new[] { "NEU", "HOL" });
            Assert.IsTrue(seed.SaveMeta(meta));

            yield return OpenTitle();
            yield return Press(b => b.name == "NewGameFive", "5층 모드");
            Assert.IsFalse(Named("Class_NEU").interactable);
            yield return Press(b => b.name == "Class_HOL", "신성");

            var run = Map.Run;
            Assert.AreEqual((RunMode.FiveFloors, "HOL", 80, 0), (run.Mode, run.StartClass, run.MaxHp, run.Gold));
            CollectionAssert.AreEqual(new[] { "REL_FORBIDDEN_CANDLE" }, run.Relics);
            CollectionAssert.AreEqual(ClassSelectionFlow.StartDeck("HOL"), run.Deck.Select(c => c.CardId).ToArray());
            Assert.AreEqual(45, Buttons.Count(b => TextOf(b).StartsWith("F") && TextOf(b).Contains("-N")));

            var saved = new SaveFileStore(_saveDirectory).LoadRun();
            Assert.AreEqual(2, saved.SaveVersion);
            Assert.AreEqual(RunSavePhase.Map, saved.Phase);

            yield return Press(b => b.name == "PauseGame", "일시정지");
            yield return Press(b => b.name == "PauseToTitle", "타이틀로");
            yield return Press(b => b.name == "ContinueGame", "이어하기");
            Assert.AreEqual((run.RunId, RunMode.FiveFloors, "HOL"), (Map.Run.RunId, Map.Run.Mode, Map.Run.StartClass));
        }

        [UnityTest]
        public IEnumerator TwoFloorMode_StillStartsDirectlyAsVersionOneSave()
        {
            yield return OpenTitle();
            yield return Press(b => b.name == "NewGame", "2층 모드");
            Assert.IsFalse(Active("ClassSelect"));
            Assert.AreEqual(RunMode.TwoFloors, Map.Run.Mode);
            Assert.AreEqual(1, new SaveFileStore(_saveDirectory).LoadRun().SaveVersion);
            Assert.AreEqual(18, Buttons.Count(b => TextOf(b).StartsWith("F") && TextOf(b).Contains("-N")));
        }

        [UnityTest]
        public IEnumerator FiveFloor_ContinueFromFloorTwo_ShopNodeOpensShopInsteadOfPassingThrough()
        {
            var store = new SaveFileStore(_saveDirectory);
            var run = ClassSelectionFlow.StartNewRun("PM-SHOP", 11, "NEC", MetaSaveDTO.New());
            run.Floor = 2;
            run.StageIndex = 5;
            Assert.IsTrue(store.SaveRun(RunSave.Capture(run, RunSavePhase.Map)));

            yield return OpenTitle();
            yield return Press(b => b.name == "ContinueGame", "이어하기");
            Assert.AreEqual("F2-N6", Map.Run.CurrentNodeId);
            yield return Press(b => TextOf(b).StartsWith("F2-N6"), "상점 노드");
            // 임시 자동 통과는 없다: 상점 화면이 열리고 노드는 떠나기 전까지 그대로다.
            Assert.IsNotNull(GameObject.Find("ShopCanvas"));
            Assert.AreEqual("F2-N6", Map.Run.CurrentNodeId);
            Assert.IsNotNull(RunSave.Restore(store.LoadRun()).Shop);
            yield return Press(b => b.name == "LeaveShop", "떠나기");
            Assert.AreEqual("F2-N7", Map.Run.CurrentNodeId);
            Assert.AreEqual("F2-N7", RunSave.Restore(store.LoadRun()).CurrentNodeId);
            Assert.IsNull(RunSave.Restore(store.LoadRun()).Shop);
        }
    }
}
