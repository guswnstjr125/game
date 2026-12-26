using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using TMPro;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using DarkLegion.Core;

namespace DarkLegion.Tests.PlayMode
{
    /// <summary>
    /// 18노드 맵 → 전투 → 결과 → 맵 (`37` §1·§2)의 Unity PlayMode 스모크. 화면은 Assembly-CSharp에 있어 리플렉션으로 만든다.
    /// 전투 승패는 Core의 `EvaluateOutcome`으로 만들고(전투 규칙은 `BattleScreenPlayModeTests`와 EditMode가 본다),
    /// 여기서는 화면 전환과 표시를 본다. 마우스·드래그·글자 겹침은 batchmode에서 볼 수 없다.
    /// </summary>
    public sealed class RunMapPlayModeTests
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


        [UnitySetUp]
        public IEnumerator SetUp()
        {
            _saveDirectory = System.IO.Path.Combine(Application.temporaryCachePath, Guid.NewGuid().ToString("N"));
            yield return OpenTitle();
            Assert.IsFalse(Buttons.Single(b => b.name == "ContinueGame").interactable);
            yield return Press(b => b.name == "NewGame", "새 게임");
        }

        [UnityTest]
        public IEnumerator RunScreens_RenderOnDisplayOneAndRetirePreviousInputImmediately()
        {
            Assert.IsTrue(Camera.allCameras.Any(camera => camera.targetDisplay == 0 && camera.targetTexture == null));
            Assert.IsNull(GameObject.Find("Title"));
            yield return Press(b => TextOf(b).StartsWith("F1-N1"), "F1-N1");
            Assert.IsNull(GameObject.Find("MapRoot"));
            var battle = GameObject.Find("BattleScreen");
            Assert.NotNull(battle);
            Assert.NotNull(GameObject.Find("BattleCanvas")?.GetComponent<GraphicRaycaster>());
            battle.SetActive(false);
            Assert.IsNull(GameObject.Find("BattleCanvas"));
            battle.SetActive(true);
            yield return EndBattle(BattleOutcome.Victory);
            yield return Press(b => TextOf(b) == "결과 보기", "결과 보기");
            Assert.IsNull(GameObject.Find("BattleCanvas"));
        }

        [TearDown]
        public void TearDown()
        {
            // 화면 정리는 RunMapView.OnDestroy와 BattleScreenView.OnDestroy가 한다. 남은 것이 있으면 이름으로 지운다.
            foreach (var name in new[] { "BattleScreen", "EventScreen", "RestScreen", "MapCanvas", "BattleCanvas", "EventCanvas", "RestCanvas", "EventSystem" })
            {
                var go = GameObject.Find(name);
                if (go != null) UnityEngine.Object.DestroyImmediate(go);
            }
            if (_root != null) UnityEngine.Object.DestroyImmediate(_root);
            if (System.IO.Directory.Exists(_saveDirectory)) System.IO.Directory.Delete(_saveDirectory, true);
        }

        RunMapSession Map => (RunMapSession)_view.GetType().GetField("_map", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(_view);

        BattleResultView Result => (BattleResultView)_view.GetType()
            .GetField("_result", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(_view);

        static Button[] Buttons => UnityEngine.Object.FindObjectsByType<Button>(FindObjectsSortMode.None);

        static string TextOf(Button b) => b.GetComponentInChildren<TMP_Text>().text;

        static string AllText() => string.Join("\n", UnityEngine.Object.FindObjectsByType<TMP_Text>(FindObjectsSortMode.None).Select(t => t.text));

        /// <summary>보상 카드 버튼을 후보 순서대로 찾는다. 이름이 같은 카드가 있을 수 있어 글자로 고르지 않는다.</summary>
        Button[] CardChoiceButtons()
        {
            var root = (Transform)_view.GetType().GetField("_choicesRoot", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(_view);
            return Enumerable.Range(0, Result.CardChoices.Length).Select(i => root.GetChild(i).GetComponent<Button>()).ToArray();
        }

        /// <summary>후보 버튼은 공식 displayName만 보이고 내부 ID는 보이지 않는다 (RC-UI06·07).</summary>
        void AssertCardChoicesShowOfficialNamesOnly()
        {
            var names = ((OfficialProductCatalog)_view.GetType().GetProperty("OfficialCatalog").GetValue(_view)).Raw.Schema
                .RowsOf(SchemaTableNames.CardDef).ToDictionary(r => r.Str("id"), r => r.Str("displayName"));
            var buttons = CardChoiceButtons();
            string shown = AllText();
            for (int i = 0; i < buttons.Length; i++)
            {
                string id = Result.CardChoices[i];
                Assert.IsTrue(names.ContainsKey(id), id + "는 공식 카드여야 한다");
                Assert.AreEqual(names[id], TextOf(buttons[i]), id);
                StringAssert.DoesNotContain(id, shown);
            }
            StringAssert.DoesNotContain("[MISSING", shown);
        }

        /// <summary>저장된 보상 선택을 내부 ID로 읽는다.</summary>
        static string SavedPick(SaveFileStore store)
        {
            var reward = store.LoadRun().Reward;
            return reward.SelectedCard < 0 ? null : reward.CardChoices[reward.SelectedCard];
        }

        IEnumerator Press(Func<Button, bool> match, string what)
        {
            var button = Buttons.FirstOrDefault(match);
            Assert.NotNull(button, what + " 버튼이 없습니다");
            button.onClick.Invoke();
            yield return null;
            yield return null;
        }

        Component BattleView()
        {
            var go = GameObject.Find("BattleScreen");
            Assert.NotNull(go, "전투 화면이 열리지 않았습니다");
            var type = Type.GetType("DarkLegion.UI.BattleScreenView, Assembly-CSharp");
            return go.GetComponent(type);
        }

        IEnumerator EndBattle(BattleOutcome outcome)
        {
            var battle = BattleView();
            var session = (BattleScreenSession)battle.GetType().GetField("_session", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(battle);
            if (outcome == BattleOutcome.Victory)
            {
                var context = session.Context;
                while (context.PendingWaveCount > 0)
                {
                    int pendingWaves = context.PendingWaveCount;
                    foreach (var enemy in context.Enemies.Where(enemy => !enemy.IsDead).ToArray())
                    {
                        enemy.CurrentHP = 1;
                        context.Queue.EnqueueMain(new DamageAction { Source = context.Player, Target = enemy, BaseDamage = 1, IsStatusTick = true });
                    }
                    context.Queue.Process();
                    Assert.AreEqual(BattleOutcome.None, context.EndTurn(), "중간 웨이브는 전투를 종료하지 않는다");
                    Assert.AreEqual(pendingWaves - 1, context.PendingWaveCount, "다음 웨이브 진행");
                }
                Assert.AreEqual(BattleOutcome.Victory, context.EvaluateOutcome(context.Player.CurrentHP, 0));
            }
            else
            {
                session.Context.Player.CurrentHP = 0;
                session.Context.EvaluateOutcome(0, 2);
            }
            battle.GetType().GetMethod("Refresh", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(battle, null);
            yield return null;
        }

        [UnityTest]
        public IEnumerator PauseForfeit_CancelKeepsRunAndConfirmSettlesThenReturnsToTitle()
        {
            var store = new SaveFileStore(_saveDirectory);
            var id = Map.Run.RunId;
            yield return Press(b => b.name == "PauseGame", "일시정지");
            yield return Press(b => b.name == "OpenForfeit", "런 포기");
            yield return Press(b => b.name == "CancelForfeit", "취소");
            Assert.AreEqual(RunSavePhase.Map, store.LoadRun().Phase);

            yield return Press(b => b.name == "OpenForfeit", "런 포기");
            yield return Press(b => b.name == "ConfirmForfeit", "런 포기 확인");
            Assert.AreEqual(RunOutcome.Forfeit, Map.Run.Outcome);
            Assert.AreEqual(id, store.LoadMeta().LastSettledRunId);
            yield return Press(b => TextOf(b) == "타이틀로", "결과에서 타이틀로");
            Assert.IsFalse(store.HasRunSlot);
        }

        [UnityTest]
        public IEnumerator PauseFromMap_CanResumeOrReturnToTitleAndContinue()
        {
            var id = Map.Run.RunId;
            yield return Press(b => b.name == "PauseGame", "일시정지");
            yield return Press(b => TextOf(b).StartsWith("F1-N1"), "정지 중 맵 입력");
            Assert.IsNull(GameObject.Find("BattleScreen"));
            yield return Press(b => b.name == "ResumeGame", "계속");
            Assert.AreEqual(id, Map.Run.RunId);

            yield return Press(b => b.name == "PauseGame", "일시정지");
            yield return Press(b => b.name == "PauseToTitle", "타이틀로");
            yield return Press(b => b.name == "ContinueGame", "이어하기");
            Assert.AreEqual(id, Map.Run.RunId);
            Assert.AreEqual("F1-N1", Map.Run.CurrentNodeId);
        }

        [UnityTest]
        public IEnumerator PauseFromBattle_ResumeKeepsBattleAndTitleKeepsEntrySave()
        {
            yield return Press(b => TextOf(b).StartsWith("F1-N1"), "전투");
            var battle = BattleView();
            var seed = Map.Run.NodeSeed;
            yield return Press(b => b.name == "PauseGame", "일시정지");
            yield return Press(b => b.name == "ResumeGame", "계속");
            Assert.AreSame(battle, BattleView());

            yield return Press(b => b.name == "PauseGame", "일시정지");
            yield return Press(b => b.name == "PauseToTitle", "타이틀로");
            Assert.IsNull(GameObject.Find("BattleScreen"));
            yield return Press(b => b.name == "ContinueGame", "이어하기");
            Assert.NotNull(BattleView());
            Assert.AreEqual(seed, Map.Run.NodeSeed);
        }

        /// <summary>
        /// FIX-QA-01 (#371): 전투 일시정지 중 손패·칸·명령 클릭과 전투 버튼이 전투 상태와 선택을 바꾸지 않고,
        /// 메뉴 밖 화면 전체가 입력을 막으며, 재개 후 같은 입력이 정상 동작한다 (RD-02 §5·§7).
        /// </summary>
        [UnityTest]
        public IEnumerator FixQa01_PauseFromBattle_BlocksBattleClicksAndWholeScreen_ResumeRestores()
        {
            yield return Press(b => TextOf(b).StartsWith("F1-N1"), "전투");
            var battle = BattleView();
            var session = (BattleScreenSession)battle.GetType().GetField("_session", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(battle);
            var canvas = GameObject.Find("BattleCanvas");
            var before = Fingerprint(battle, session);
            var outside = new[] { new Vector2(4f, 4f), new Vector2(Screen.width - 4f, Screen.height - 4f), new Vector2(Screen.width * 0.5f, 4f), CenterOf(HandRow(battle).GetChild(0)) };

            yield return Press(b => b.name == "PauseGame", "일시정지");
            Assert.IsTrue(session.Paused, "전투 세션에 일시정지 차단 사유가 걸린다");
            foreach (var point in outside)
                Assert.AreEqual("PauseShield", TopHit(point), "메뉴 밖 " + point + " 입력은 일시정지 차단 영역이 받는다");

            // 재현 A: 손패 카드 → 빈 칸 클릭. 재현 B: 명령 버튼 클릭. 그 밖의 칸·우클릭 조회·전투 버튼(턴 종료·희생·융합·더미).
            var clickers = canvas.GetComponentsInChildren<MonoBehaviour>().Where(m => m.GetType().Name == "Clicker").ToArray();
            Assert.IsNotEmpty(clickers);
            foreach (var clicker in clickers)
            {
                foreach (var button in new[] { PointerEventData.InputButton.Left, PointerEventData.InputButton.Right })
                {
                    if (clicker == null) continue;
                    ExecuteEvents.Execute(clicker.gameObject, new PointerEventData(EventSystem.current) { button = button }, ExecuteEvents.pointerClickHandler);
                }
            }
            yield return null;
            foreach (var button in canvas.GetComponentsInChildren<Button>()) button.onClick.Invoke();
            yield return null;
            Assert.AreEqual(before, Fingerprint(battle, session), "일시정지 중 전투 상태·선택·창 불변");
            Assert.IsTrue(GameObject.Find("ResumeGame") != null, "일시정지 메뉴는 그대로 열려 있다");

            yield return Press(b => b.name == "ResumeGame", "계속");
            Assert.IsFalse(session.Paused, "재개하면 일시정지 차단 사유만 풀린다");
            Assert.AreNotEqual("PauseShield", TopHit(outside[0]), "재개 후 차단 영역이 사라진다");
            var snap = session.Capture();
            int index = Array.FindIndex(snap.Hand, c => c.Playable);
            Assert.GreaterOrEqual(index, 0, "재개 후 사용할 수 있는 카드가 있다");
            ExecuteEvents.Execute(HandRow(battle).GetChild(index).gameObject, new PointerEventData(EventSystem.current) { button = PointerEventData.InputButton.Left }, ExecuteEvents.pointerClickHandler);
            yield return null;
            Assert.AreEqual(snap.Hand[index].InstanceId, Field<int>(battle, "_selectedCard"), "재개 후 손패 클릭이 정상 동작한다");
        }

        static string Fingerprint(Component battle, BattleScreenSession session)
        {
            var c = session.Context;
            return string.Join("|", new[]
            {
                "HP " + c.Player.CurrentHP, "Crystal " + c.Player.CurrentCrystal, "Turn " + c.Turn, "State " + c.State,
                "Hand " + string.Join(",", c.Player.Deck.Hand.Select(card => card.InstanceId.ToString()).ToArray()),
                "Allies " + string.Join(",", c.Allies.Select(a => a.UnitId + "@" + c.Field.PositionOf(a) + ":" + a.RemainingAttacks + ":" + a.CurrentHP).ToArray()),
                "Enemies " + string.Join(",", c.Enemies.Select(e => e.UnitId + ":" + e.CurrentHP).ToArray()),
                "Tutorial " + session.TutorialStep, "Choice " + session.Capture().Choice,
                "SelectedCard " + Field<int>(battle, "_selectedCard"), "SelectedAlly " + Field<string>(battle, "_selectedAlly"), "Modal " + Field<bool>(battle, "_modal"),
            });
        }

        static T Field<T>(Component battle, string name) =>
            (T)battle.GetType().GetField(name, BindingFlags.NonPublic | BindingFlags.Instance).GetValue(battle);

        static RectTransform HandRow(Component battle) => Field<RectTransform>(battle, "_handRow");

        static Vector2 CenterOf(Transform target) => RectTransformUtility.WorldToScreenPoint(null, ((RectTransform)target).position);

        static string TopHit(Vector2 point)
        {
            var hits = new List<RaycastResult>();
            EventSystem.current.RaycastAll(new PointerEventData(EventSystem.current) { position = point }, hits);
            return hits.Count == 0 ? "(없음)" : hits[0].gameObject.name;
        }

        [Test]
        public void DisplayResolution_UsesOnlyD59IntegerScaleAndFitsMonitor()
        {
            var type = Type.GetType("DarkLegion.UI.RunMapView, Assembly-CSharp");
            Assert.NotNull(type);
            var select = type.GetMethod("SelectSupportedResolution", BindingFlags.Static | BindingFlags.NonPublic);
            Assert.NotNull(select);
            Assert.AreEqual(new Vector2Int(2560, 1440), select.Invoke(null, new object[] { 3840, 2560, 1440 }));
            Assert.AreEqual(new Vector2Int(1920, 1080), select.Invoke(null, new object[] { 2560, 1920, 1080 }));
            Assert.AreEqual(new Vector2Int(1280, 720), select.Invoke(null, new object[] { 1280, 1366, 768 }));
            Assert.AreEqual(new Vector2Int(1280, 720), select.Invoke(null, new object[] { 1280, 1024, 768 }));
            var scaler = GameObject.Find("MapCanvas").GetComponent<CanvasScaler>();
            Assert.AreEqual(CanvasScaler.ScreenMatchMode.Expand, scaler.screenMatchMode);
        }

        [UnityTest]
        public IEnumerator NewGame_WithActiveSlot_CancelPreservesAndConfirmReplacesOnce()
        {
            var store = new SaveFileStore(_saveDirectory);
            var previous = store.LoadRun();
            UnityEngine.Object.Destroy(_root);
            yield return null;
            yield return null;
            yield return OpenTitle();

            yield return Press(b => b.name == "NewGame", "새 게임");
            StringAssert.Contains("기존 런 포기", AllText());
            yield return Press(b => b.name == "CancelReplaceRun", "취소");
            Assert.AreEqual(previous.RunId, store.LoadRun().RunId);
            Assert.IsTrue(Buttons.Single(b => b.name == "ContinueGame").interactable);

            yield return Press(b => b.name == "NewGame", "새 게임");
            var confirm = Buttons.Single(b => b.name == "ConfirmReplaceRun");
            confirm.onClick.Invoke();
            var savedId = store.LoadRun().RunId;
            confirm.onClick.Invoke();
            Assert.AreNotEqual(previous.RunId, savedId);
            Assert.AreEqual(savedId, store.LoadRun().RunId);
            Assert.AreEqual("F1-N1", Map.Run.CurrentNodeId);
            Assert.IsNull(store.LoadMeta().LastSettledRunId);
        }

        [UnityTest]
        public IEnumerator Continue_RestartsBattleFromItsEntryCheckpoint()
        {
            yield return Press(b => TextOf(b).StartsWith("F1-N1"), "F1-N1");
            var seed = Map.Run.NodeSeed;
            UnityEngine.Object.Destroy(_root);
            yield return null;
            yield return null;
            yield return OpenTitle();

            Assert.IsTrue(Buttons.Single(b => b.name == "ContinueGame").interactable);
            yield return Press(b => b.name == "ContinueGame", "이어하기");
            Assert.NotNull(BattleView());
            Assert.AreEqual(seed, Map.Run.NodeSeed);
            Assert.AreEqual("F1-N1", Map.Run.CurrentNodeId);
        }

        [UnityTest]
        public IEnumerator Continue_RestoresConfirmedRestWithoutHealingTwice()
        {
            yield return ShowNode(1, 8);
            Map.Run.CurrentHp = 50;
            yield return Press(b => TextOf(b).StartsWith("F1-N8"), "휴식 노드");
            yield return Press(b => Named(b, "Heal"), "회복");
            yield return Press(b => Named(b, "Confirm"), "회복 확정");
            UnityEngine.Object.Destroy(_root);
            yield return null;
            yield return null;
            yield return OpenTitle();

            yield return Press(b => b.name == "ContinueGame", "이어하기");
            Assert.AreEqual((8, 74), (Map.Run.Node, Map.Run.CurrentHp));
            yield return Press(b => Named(b, "Continue"), "휴식 결과 계속");
            Assert.AreEqual((9, 74), (Map.Run.Node, Map.Run.CurrentHp));
        }

        [UnityTest]
        public IEnumerator RepeatedNodeAndRewardCallbacks_AdvanceExactlyOneNode()
        {
            var store = new SaveFileStore(_saveDirectory);
            var node = Buttons.Single(b => TextOf(b).StartsWith("F1-N1"));
            node.onClick.Invoke();
            var battle = BattleView();
            node.onClick.Invoke();
            Assert.AreSame(battle, BattleView());
            Assert.AreEqual(RunSavePhase.BattleEntry, store.LoadRun().Phase);
            yield return null;

            yield return EndBattle(BattleOutcome.Victory);
            var result = Buttons.Single(b => TextOf(b) == "결과 보기");
            result.onClick.Invoke();
            result.onClick.Invoke();
            Assert.AreEqual(RunSavePhase.RewardPending, store.LoadRun().Phase);
            Assert.AreEqual("F1-N1", store.LoadRun().Map.CurrentNodeId);

            var confirm = Buttons.Single(b => TextOf(b) == "카드 건너뛰고 확정");
            confirm.onClick.Invoke();
            confirm.onClick.Invoke();
            var save = store.LoadRun();
            Assert.AreEqual(RunSavePhase.Map, save.Phase);
            Assert.AreEqual("F1-N2", save.Map.CurrentNodeId);
            CollectionAssert.AreEqual(new[] { "F1-N1" }, save.Map.VisitedNodeIds);
        }

        [UnityTest]
        public IEnumerator Continue_RestoresBattleRewardChoiceAndAdvancesOnlyOnce()
        {
            var store = new SaveFileStore(_saveDirectory);
            int goldBefore = Map.Run.Gold;
            yield return Press(b => TextOf(b).StartsWith("F1-N1"), "F1-N1 전투 진입");
            yield return EndBattle(BattleOutcome.Victory);
            yield return Press(b => TextOf(b) == "결과 보기", "전투 보상 열기");
            var reward = Result;
            int expectedGold = reward.RewardGold;
            string expectedCard = reward.CardChoices[1];
            AssertCardChoicesShowOfficialNamesOnly();
            var second = CardChoiceButtons()[1];
            yield return Press(b => b == second, "보상 카드 선택");
            Assert.AreEqual(RunSavePhase.RewardPending, store.LoadRun().Phase);
            Assert.AreEqual(expectedCard, SavedPick(store), "고른 카드의 내부 ID가 저장됩니다");

            UnityEngine.Object.Destroy(_root);
            yield return null;
            yield return null;
            yield return OpenTitle();
            yield return Press(b => b.name == "ContinueGame", "보상 이어하기");
            Assert.AreEqual((1, goldBefore), (Map.Run.Node, Map.Run.Gold), "복구 전에는 보상 미지급");
            CollectionAssert.AreEqual(reward.CardChoices, Result.CardChoices, "선택 후보 복구");
            AssertCardChoicesShowOfficialNamesOnly();
            Assert.AreEqual(expectedCard, SavedPick(store), "고른 카드 복구");
            yield return Press(b => TextOf(b).StartsWith("확정: "), "보상 확정");

            Assert.AreEqual((2, expectedGold, 11), (Map.Run.Node, Map.Run.Gold, Map.Run.Deck.Count));
            Assert.AreEqual(expectedCard, Map.Run.Deck.Last().CardId);
            Assert.AreEqual(RunSavePhase.Map, store.LoadRun().Phase);
            Assert.AreEqual(1, store.LoadRun().Map.VisitedNodeIds.Count);
        }

        [UnityTest]
        public IEnumerator RunMapView_CompletesAllEighteenNodesAcrossBothFloors()
        {
            var store = new SaveFileStore(_saveDirectory);
            var nodeKinds = new[]
            {
                "Battle", "Battle", "Event", "Battle", "Elite", "Event", "Battle", "Rest", "Boss",
                "Battle", "Battle", "Event", "Battle", "Elite", "Event", "Battle", "Rest", "Boss"
            };

            for (int i = 0; i < nodeKinds.Length; i++)
            {
                int floor = i / 9 + 1;
                int node = i % 9 + 1;
                string nodeId = "F" + floor + "-N" + node;
                bool forcedBattle = nodeId == "F1-N3";
                if (forcedBattle) UseSecondEventBranch("EVT_SOUL_PRISON");
                yield return Press(b => TextOf(b).StartsWith(nodeId), nodeId + " 진입");

                if (nodeKinds[i] == "Battle" || nodeKinds[i] == "Elite" || nodeKinds[i] == "Boss")
                {
                    yield return EndBattle(BattleOutcome.Victory);
                    yield return Press(b => TextOf(b) == "결과 보기", nodeId + " 전투 결과");
                    if (nodeKinds[i] == "Elite") yield return Press(b => TextOf(b).StartsWith("유물 "), nodeId + " 유물 선택");
                    yield return Press(b => TextOf(b) == "카드 건너뛰고 확정", nodeId + " 보상 확정");
                }
                else if (nodeKinds[i] == "Event")
                {
                    if (forcedBattle)
                        yield return Press(b => b.name == "Option1", nodeId + " 영혼 감옥 강제 전투 선택");
                    else yield return Press(b => b.name == "Option3", nodeId + " 이벤트 안전 선택");
                    yield return Press(b => b.name == "Continue", nodeId + " 이벤트 계속");
                    if (forcedBattle)
                    {
                        Assert.AreEqual(RunSavePhase.BattleEntry, store.LoadRun().Phase, "강제 전투 진입 체크포인트");
                        Assert.IsTrue(store.LoadRun().BattleEntryEvent.Result.ForcedBattle);
                        yield return EndBattle(BattleOutcome.Victory);
                        yield return Press(b => TextOf(b) == "결과 보기", nodeId + " 강제 전투 결과");
                        yield return Press(b => TextOf(b) == "카드 건너뛰고 확정", nodeId + " 강제 전투 보상 확정");
                    }
                }
                else
                {
                    yield return Press(b => b.name == "Upgrade", nodeId + " 휴식 강화 선택");
                    yield return Press(b => b.name.StartsWith("Card"), nodeId + " 강화 카드 선택");
                    yield return Press(b => b.name == "Confirm", nodeId + " 강화 확정");
                    yield return Press(b => b.name == "Continue", nodeId + " 휴식 계속");
                }

                Assert.AreEqual(i + 1, store.LoadRun().Map.VisitedNodeIds.Count, nodeId + " 방문 기록");
                if (i < nodeKinds.Length - 1)
                {
                    Assert.AreEqual(RunSavePhase.Map, store.LoadRun().Phase, nodeId + " 다음 맵 저장");
                    Assert.AreEqual(floor == 1 && node == 9 ? (2, 1) : node == 9 ? (2, 1) : (floor, node + 1),
                        (store.LoadRun().Floor, store.LoadRun().StageIndex + 1), nodeId + " 다음 위치");
                }
            }

            Assert.AreEqual(RunOutcome.Victory, Map.Run.Outcome);
            Assert.AreEqual(18, store.LoadRun().Map.VisitedNodeIds.Count);
            Assert.AreEqual(2, store.LoadRun().Settlement.ClearedFloors.Count, "두 층 정산 기록");
        }

        [UnityTest]
        public IEnumerator Start_ShowsEighteenNodes_WithFirstNodeCurrent()
        {
            Assert.NotNull(Map, AllText());
            var nodeButtons = Buttons.Where(b => TextOf(b).StartsWith("F")).OrderBy(b => TextOf(b), StringComparer.Ordinal).ToArray();
            Assert.AreEqual(18, nodeButtons.Length);
            StringAssert.Contains("HP 80/80", AllText());
            StringAssert.Contains("F1-N1\n전투\n현재", TextOf(nodeButtons[0]));
            StringAssert.Contains("F1-N3\n이벤트", TextOf(nodeButtons[2]));
            StringAssert.Contains("F2-N9\n보스", TextOf(nodeButtons[17]));
            StringAssert.Contains("노드를 눌러 전투에 들어갑니다", AllText());
            yield break;
        }

        [UnityTest]
        public IEnumerator UpcomingNode_DoesNotOpenBattle()
        {
            yield return Press(b => TextOf(b).StartsWith("F1-N2"), "F1-N2");
            Assert.IsNull(GameObject.Find("BattleScreen"), "현재 노드가 아니면 들어가지 않습니다");
            Assert.AreEqual(1, Map.Capture().Node);
        }

        [UnityTest]
        public IEnumerator Victory_Result_ThenMapAdvancesToNode2()
        {
            yield return Press(b => TextOf(b).StartsWith("F1-N1"), "F1-N1");
            Assert.NotNull(GameObject.Find("BattleScreen"));
            Assert.IsFalse(Buttons.Any(b => TextOf(b) == "결과 보기"), "전투 중에는 결과 보기가 없습니다");

            yield return EndBattle(BattleOutcome.Victory);
            yield return Press(b => TextOf(b) == "결과 보기", "결과 보기");
            Assert.IsNull(GameObject.Find("BattleScreen"), "결과 화면으로 넘어가면 전투 화면은 닫힙니다");
            StringAssert.Contains("승리", AllText());
            StringAssert.Contains("F1-N1 전투", AllText());
            StringAssert.Contains("HP 80 → 80 / 80", AllText());
            Assert.AreEqual(1, Map.Capture().Node, "확정하기 전에는 노드가 그대로");
            Assert.IsFalse(Buttons.Any(b => TextOf(b) == "타이틀로"), "일반 승리에는 다시 시작이 없습니다");
            var result = Result;
            Assert.AreEqual(3, result.CardChoices.Length);
            AssertCardChoicesShowOfficialNamesOnly();
            Assert.IsTrue(Buttons.Any(b => TextOf(b) == "카드 건너뛰고 확정"), "고르지 않으면 건너뛰기로 확정");

            // 두 번째 후보를 고르면 확정 버튼이 그 카드 이름으로 바뀐다
            var second = CardChoiceButtons()[1];
            yield return Press(b => b == second, "두 번째 카드 후보");
            Assert.AreEqual(result.CardChoices[1], SavedPick(new SaveFileStore(_saveDirectory)), "고른 카드의 내부 ID가 저장됩니다");
            Assert.IsTrue(Buttons.Any(b => TextOf(b).StartsWith("확정: ")));
            Assert.AreEqual(1, Map.Capture().Node, "고르기만 해서는 확정되지 않습니다");
            Assert.AreEqual(0, Map.Capture().Gold);

            yield return Press(b => TextOf(b).StartsWith("확정: "), "확정");
            var snap = Map.Capture();
            Assert.AreEqual(2, snap.Node);
            Assert.AreEqual(11, snap.DeckCount, "고른 카드가 덱에 들어갑니다");
            Assert.AreEqual(result.CardChoices[1], Map.Run.Deck.Last().CardId);
            Assert.AreEqual(result.RewardGold, snap.Gold);
            Assert.IsFalse(Buttons.Any(b => TextOf(b).StartsWith("확정")), "확정한 뒤 보상 화면은 닫힙니다");
            Assert.AreEqual(MapNodeState.Visited, snap.Nodes[0].State);
            StringAssert.Contains("F1-N1\n전투\n완료", Buttons.First(b => TextOf(b).StartsWith("F1-N1")).GetComponentInChildren<TMP_Text>().text);
            StringAssert.Contains("F1-N2 전투: 노드를 눌러", AllText());
        }

        [UnityTest]
        public IEnumerator Victory_SkipCard_TakesGoldOnly()
        {
            yield return Press(b => TextOf(b).StartsWith("F1-N1"), "F1-N1");
            yield return EndBattle(BattleOutcome.Victory);
            yield return Press(b => TextOf(b) == "결과 보기", "결과 보기");
            var gold = Result.RewardGold;

            yield return Press(b => TextOf(b) == "카드 건너뛰고 확정", "건너뛰기 확정");
            Assert.AreEqual(2, Map.Capture().Node);
            Assert.AreEqual(10, Map.Capture().DeckCount);
            Assert.AreEqual(gold, Map.Capture().Gold);
        }

        [UnityTest]
        public IEnumerator EliteVictory_RelicMustBePicked_ThenConfirmAdvances()
        {
            // F1-N5 엘리트를 현재 노드로 만들고 맵을 다시 그린다
            Map.Run.StageIndex = 4;
            _view.GetType().GetMethod("RefreshMap", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(_view, null);
            yield return null;

            yield return Press(b => TextOf(b).StartsWith("F1-N5"), "F1-N5");
            yield return EndBattle(BattleOutcome.Victory);
            yield return Press(b => TextOf(b) == "결과 보기", "결과 보기");

            StringAssert.Contains("승리", AllText());
            StringAssert.Contains("유물 1개를 고르세요", AllText());
            Assert.IsFalse(Buttons.Any(b => TextOf(b) == "타이틀로"), "유물 선택 대기에서는 재시작 버튼이 없습니다");
            foreach (var name in new[] { "낡은 뼈조각", "독이 든 가시", "피 묻은 장갑" })
                Assert.IsTrue(Buttons.Any(b => TextOf(b) == "유물 " + name), name + " 유물 후보 버튼");

            var confirm = Buttons.First(b => TextOf(b) == "유물을 고르세요");
            Assert.IsFalse(confirm.interactable, "유물을 고르기 전에는 확정 버튼이 눌리지 않습니다");
            confirm.onClick.Invoke();
            yield return null;
            Assert.AreEqual(5, Map.Capture().Node, "유물을 고르지 않고 확정해도 노드는 그대로");
            Assert.AreEqual(0, Map.Capture().Gold);

            yield return Press(b => TextOf(b) == "유물 독이 든 가시", "REL_COM_002");
            Assert.IsTrue(Buttons.Any(b => TextOf(b) == "카드 건너뛰고 확정" && b.interactable));
            yield return Press(b => TextOf(b) == "카드 건너뛰고 확정", "확정");

            Assert.AreEqual(6, Map.Capture().Node);
            CollectionAssert.AreEqual(new[] { "REL_BLOOD_CHALICE", "REL_COM_002" }, Map.Run.Relics);
            Assert.AreEqual(10, Map.Capture().DeckCount);
            Assert.AreEqual(RunOutcome.InProgress, Map.Capture().Outcome);
        }

        IEnumerator ShowNode(int floor, int node)
        {
            Map.Run.Floor = floor;
            Map.Run.StageIndex = node - 1;
            _view.GetType().GetMethod("RefreshMap", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(_view, null);
            yield return null;
        }

        void UseSecondEventBranch(string eventId)
        {
            Map.Run.NodeEventIds[Map.Run.CurrentNodeId] = eventId;
            for (long seed = 1; seed <= 40; seed++)
            {
                Map.Run.RngSeed = seed;
                var rng = new BattleRandom(Map.Run.NodeSeed);
                rng.NextFloat();
                if (!rng.Chance(0.5)) return;
            }
            Assert.Fail("50% 두 번째 분기의 테스트 시드를 찾지 못했습니다");
        }

        static bool Named(Button button, string name) => button.gameObject.name == name;

        [UnityTest]
        public IEnumerator Event_ContinueReturnsToMapAndChargesOnce()
        {
            yield return ShowNode(1, 3);
            yield return Press(b => TextOf(b).StartsWith("F1-N3"), "이벤트 노드");
            Assert.NotNull(GameObject.Find("EventScreen"));
            yield return Press(b => Named(b, "Option3"), "이벤트 세 번째 선택");
            Assert.AreEqual(3, Map.Run.Node);

            var next = Buttons.Single(b => Named(b, "Continue"));
            next.onClick.Invoke();
            next.onClick.Invoke();
            yield return null;
            Assert.IsNull(GameObject.Find("EventScreen"));
            Assert.AreEqual((4, 1), (Map.Run.Node, Map.Run.FusionCharge));
            yield return Press(b => TextOf(b).StartsWith("F1-N4"), "다음 전투 노드");
            Assert.NotNull(GameObject.Find("BattleScreen"));
        }

        [UnityTest]
        public IEnumerator ForcedEventVictory_ConfirmsNormalRewardAndReturnsToMap()
        {
            yield return ShowNode(1, 3);
            UseSecondEventBranch("EVT_SOUL_PRISON");
            yield return Press(b => TextOf(b).StartsWith("F1-N3"), "영혼 감옥 노드");
            yield return Press(b => Named(b, "Option1"), "우리를 부순다");
            yield return Press(b => Named(b, "Continue"), "강제 전투 시작");
            Assert.IsNull(GameObject.Find("EventScreen"));
            yield return EndBattle(BattleOutcome.Victory);
            yield return Press(b => TextOf(b) == "결과 보기", "강제 전투 결과");
            Assert.AreEqual((3, 0, 0), (Map.Run.Node, Map.Run.Gold, Map.Run.FusionCharge));
            var result = Result;
            Assert.That(result.RewardGold, Is.InRange(5, 10));
            Assert.IsFalse(result.NeedsRelicChoice);
            Assert.AreEqual(3, result.CardChoices.Length);
            yield return Press(b => TextOf(b) == "카드 건너뛰고 확정", "강제 전투 보상 확정");
            Assert.AreEqual((4, result.RewardGold, 1), (Map.Run.Node, Map.Run.Gold, Map.Run.FusionCharge));
            Assert.IsFalse(Map.ConfirmReward(null, null));
        }

        [UnityTest]
        public IEnumerator ForcedEventDefeat_EndsRunWithoutRewardOrNodeCompletion()
        {
            yield return ShowNode(1, 3);
            UseSecondEventBranch("EVT_SOUL_PRISON");
            yield return Press(b => TextOf(b).StartsWith("F1-N3"), "영혼 감옥 노드");
            yield return Press(b => Named(b, "Option1"), "우리를 부순다");
            yield return Press(b => Named(b, "Continue"), "강제 전투 시작");
            yield return EndBattle(BattleOutcome.Defeat);
            yield return Press(b => TextOf(b) == "결과 보기", "강제 전투 결과");
            StringAssert.Contains("패배 — 런 종료", AllText());
            Assert.AreEqual((RunOutcome.Defeat, 3, 0, 0), (Map.Run.Outcome, Map.Run.Node, Map.Run.Gold, Map.Run.FusionCharge));
            Assert.IsFalse(Map.ConfirmReward(null, null));
        }

        [UnityTest]
        public IEnumerator FatalEvent_OpensRunDefeatWithoutCompletingNode()
        {
            yield return ShowNode(2, 6);
            Map.Run.CurrentHp = 12;
            UseSecondEventBranch("EVT_DARK_WAGER");
            yield return Press(b => TextOf(b).StartsWith("F2-N6"), "어둠의 내기 노드");
            yield return Press(b => Named(b, "Option1"), "첫 내기");
            Assert.IsNull(GameObject.Find("EventScreen"));
            Assert.IsNull(GameObject.Find("BattleScreen"));
            StringAssert.Contains("패배 — 런 종료", AllText());
            Assert.AreEqual((RunOutcome.Defeat, 6, 0), (Map.Run.Outcome, Map.Run.Node, Map.Run.FusionCharge));
            Assert.IsTrue(Buttons.Any(b => TextOf(b) == "타이틀로"));
        }

        [UnityTest]
        public IEnumerator RestHeal_ReturnsToMapAfterOneApplication()
        {
            yield return ShowNode(1, 8);
            Map.Run.CurrentHp = 50;
            yield return Press(b => TextOf(b).StartsWith("F1-N8"), "휴식 노드");
            Assert.NotNull(GameObject.Find("RestScreen"));
            yield return Press(b => Named(b, "Heal"), "회복");
            yield return Press(b => Named(b, "Confirm"), "회복 확정");
            Assert.AreEqual((8, 74), (Map.Run.Node, Map.Run.CurrentHp));
            yield return Press(b => Named(b, "Continue"), "휴식 결과 계속");
            Assert.IsNull(GameObject.Find("RestScreen"));
            Assert.AreEqual((9, 74), (Map.Run.Node, Map.Run.CurrentHp));
        }

        [UnityTest]
        public IEnumerator RestUpgrade_ReturnsToMapWithChosenCardUpgraded()
        {
            yield return ShowNode(1, 8);
            int cardId = Map.Run.Deck.First(c => c.CardId == "NEC_MON_001").InstanceId;
            yield return Press(b => TextOf(b).StartsWith("F1-N8"), "휴식 노드");
            yield return Press(b => Named(b, "Upgrade"), "강화");
            yield return Press(b => Named(b, "Card" + cardId), "뼈 병사");
            yield return Press(b => Named(b, "Confirm"), "강화 확인");
            Assert.AreEqual(8, Map.Run.Node);
            yield return Press(b => Named(b, "Continue"), "휴식 결과 계속");
            Assert.IsNull(GameObject.Find("RestScreen"));
            Assert.AreEqual(9, Map.Run.Node);
            Assert.AreEqual(cardId, Map.Run.Deck.Single(c => c.Upgraded).InstanceId);
        }

        [UnityTest]
        public IEnumerator RestWithoutAvailableChoices_CanContinueToBoss()
        {
            yield return ShowNode(1, 8);
            foreach (var card in Map.Run.Deck) card.Upgraded = true;
            yield return Press(b => TextOf(b).StartsWith("F1-N8"), "휴식 노드");
            yield return Press(b => Named(b, "Continue"), "휴식 건너뛰기");
            Assert.IsNull(GameObject.Find("RestScreen"));
            Assert.AreEqual((9, 80), (Map.Run.Node, Map.Run.CurrentHp));
            Assert.IsTrue(Map.CanEnter(1, 9));
        }

        [UnityTest]
        public IEnumerator Defeat_Result_ThenRestartStartsNewRun()
        {
            yield return Press(b => TextOf(b).StartsWith("F1-N1"), "F1-N1");
            yield return EndBattle(BattleOutcome.Defeat);
            yield return Press(b => TextOf(b) == "결과 보기", "결과 보기");
            StringAssert.Contains("패배", AllText());
            Assert.IsFalse(Buttons.Any(b => TextOf(b).StartsWith("확정") || TextOf(b).Contains("건너뛰고")), "패배하면 보상 선택이 없습니다");
            Assert.AreEqual(RunOutcome.Defeat, Map.Capture().Outcome);

            yield return Press(b => TextOf(b) == "타이틀로", "타이틀로");
            yield return Press(b => b.name == "NewGame", "새 게임");
            var snap = Map.Capture();
            Assert.AreEqual(RunOutcome.InProgress, snap.Outcome);
            Assert.AreEqual(1, snap.Node);
            Assert.AreEqual(80, snap.Hp);
            StringAssert.Contains("HP 80/80", AllText());
        }
    }
}
