using System;
using System.Collections;
using System.Linq;
using DarkLegion.Core;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace DarkLegion.Tests.PlayMode
{
    /// <summary>
    /// IMP-059A (#247): 공식 런 화면에서 떠난 화면의 늦은 콜백이 새 화면을 진행시키지 않고, 다시 들어와도 구독이 쌓이지 않는다
    /// (RD-02 §8·§11, RD-11 P02, RC-UI29).
    /// </summary>
    [Category("IMP_059A")]
    public sealed class Imp059aScreenLifetimePlayModeTests : RunScreenPlayModeBase
    {
        static Component BattleView => GameObject.Find("BattleScreen").GetComponent("BattleScreenView");

        IEnumerator LeaveToTitle()
        {
            yield return Tap(Key.Escape);
            yield return Press("PauseToTitle");
            yield return Press("ConfirmAccept");
            Assert.AreEqual(RunScreen.Title, View.Screen);
        }

        [UnityTest]
        public IEnumerator ClosedBattle_FinishCallback_DoesNotTouchTheResumedBattle()
        {
            yield return EnterBattle();
            var oldSession = Session.Battle;
            var oldView = BattleView;
            var finish = (Action)oldView.GetType().GetField("OnBattleFinished", Hidden).GetValue(oldView);
            Assert.NotNull(finish);
            yield return LeaveToTitle();
            yield return Press("ContinueRun");
            Assert.AreEqual(RunScreen.Battle, View.Screen);
            Assert.AreNotSame(oldSession, Session.Battle);
            Assert.IsTrue(oldSession.IsClosed);

            int writes = _files.RunWrites;
            finish();
            yield return Settle();
            Assert.IsNull(Session.Error, "닫힌 전투의 완료 통지가 새 전투를 비상 중단시켰다: " + Session.Error?.Code);
            Assert.AreEqual((RunScreen.Battle, writes, 1), (View.Screen, _files.RunWrites, Session.Battle.Capture().Turn));
            yield return Tap(Key.Space);
            Assert.AreEqual(2, Session.Battle.Capture().Turn, "새 전투의 입력은 그대로 받는다");
        }

        [UnityTest]
        public IEnumerator ClosedBattle_ButtonsAndRefresh_DoNotTouchTheResumedBattle()
        {
            yield return EnterBattle();
            var oldSession = Session.Battle;
            var oldView = BattleView;
            var endTurn = Named("EndTurn").onClick;
            yield return LeaveToTitle();
            yield return Press("ContinueRun");
            Assert.AreNotSame(oldSession, Session.Battle);

            int writes = _files.RunWrites;
            endTurn.Invoke();
            Win(oldSession.Context);
            oldView.GetType().GetMethod("Refresh", Hidden).Invoke(oldView, null);
            yield return Settle();
            Assert.IsNull(Session.Error);
            Assert.AreEqual((RunScreen.Battle, writes, 1), (View.Screen, _files.RunWrites, Session.Battle.Capture().Turn));
        }

        [UnityTest]
        public IEnumerator LeftScreens_ButtonCallbacks_DoNotActOnTheNextNode()
        {
            yield return StartRun();
            var oldNode = Named("Node_1").onClick;
            yield return Press("Node_1");
            KillEnemies();
            yield return Settle();
            Assert.AreEqual(RunScreen.Reward, View.Screen);
            yield return Press("RewardSkip");
            var oldReward = Named("RewardConfirm").onClick;
            yield return Press("RewardConfirm");
            Assert.AreEqual((RunScreen.Map, 2), (View.Screen, View.Run.Node));

            int writes = _files.RunWrites;
            oldNode.Invoke();
            yield return Settle();
            Assert.AreEqual((RunScreen.Map, 2, writes), (View.Screen, View.Run.Node, _files.RunWrites), "끝난 칸의 버튼이 새 현재 칸에 들어갔다");

            yield return Press("Node_2");
            KillEnemies();
            yield return Settle();
            Assert.AreEqual((RunScreen.Reward, 2), (View.Screen, View.Run.Node));
            writes = _files.RunWrites;
            oldReward.Invoke();
            yield return Settle();
            Assert.AreEqual((RunScreen.Reward, 2, writes), (View.Screen, View.Run.Node, _files.RunWrites), "이전 보상의 확정이 새 보상을 확정했다");
        }

        static int CountScreenObjects() => UnityEngine.Object.FindObjectsByType<Component>(FindObjectsInactive.Include, FindObjectsSortMode.None)
            .Count(c => c is Canvas || c is Selectable || c is UnityEngine.EventSystems.EventSystem || c.GetType().Name == "BattleScreenView");

        [UnityTest]
        public IEnumerator ReenteringTheBattle_LeavesNoScreens_AndOneInputRunsOnce()
        {
            yield return EnterBattle();
            yield return LeaveToTitle();
            yield return Press("ContinueRun");
            int first = CountScreenObjects();
            Assert.Greater(first, 0);
            for (int i = 0; i < 4; i++)
            {
                yield return LeaveToTitle();
                yield return Press("ContinueRun");
                Assert.AreEqual(first, CountScreenObjects(), "다시 들어올 때마다 화면이 쌓인다: " + (i + 2) + "회");
            }
            yield return Tap(Key.Space);
            Assert.AreEqual(2, Session.Battle.Capture().Turn);
        }

        /// <summary>실제 마우스 입력으로 누른다. 빈 곳을 누르면 EventSystem이 초점을 푼다.</summary>
        static IEnumerator ClickAt(Mouse mouse, Vector2 at)
        {
            InputSystem.QueueStateEvent(mouse, new MouseState { position = at });
            yield return null;
            InputSystem.QueueStateEvent(mouse, new MouseState { position = at }.WithButton(MouseButton.Left));
            yield return null;
            InputSystem.QueueStateEvent(mouse, new MouseState { position = at });
            yield return null;
            yield return null;
        }

        /// <summary>SCR-09 키보드 계약: Enter 타이틀, D 덱 (상세 설계서 §7).</summary>
        [UnityTest]
        public IEnumerator Result_EnterReturnsToTitle_AfterClickingElsewhere([Values("Empty", "Relic", "Deck")] string clicked)
        {
            yield return StartRun();
            yield return Tap(Key.Escape);
            yield return Press("OpenForfeit");
            yield return Press("ConfirmAccept");
            Assert.AreEqual(RunScreen.Result, View.Screen);
            int writes = _files.RunWrites;
            var added = Mouse.current == null ? InputSystem.AddDevice<Mouse>() : null;
            try
            {
                var target = clicked == "Empty" ? (RectTransform)null
                    : (RectTransform)(clicked == "Deck" ? Named("ResultDeck") : Buttons("Relic_")[0]).transform;
                yield return ClickAt(Mouse.current, target == null ? new Vector2(Screen.width * 0.02f, Screen.height * 0.02f)
                    : RectTransformUtility.WorldToScreenPoint(null, target.position));
                if (clicked == "Deck")
                {
                    Assert.Greater(Buttons("Card_").Length, 0, "최종 덱 버튼은 그대로 덱을 연다");
                    yield return Tap(Key.Escape);
                    yield return ClickAt(Mouse.current, new Vector2(Screen.width * 0.02f, Screen.height * 0.02f));
                }
                Assert.AreEqual(RunScreen.Result, View.Screen);
                yield return Tap(Key.Enter);
                Assert.AreEqual(RunScreen.Title, View.Screen, "화면에 적힌 Enter가 타이틀로 보내지 않았다");
                Assert.IsTrue(Named("NewRun") != null && Named("StartRun") == null, "같은 Enter가 타이틀의 버튼까지 눌렀다");
                yield return Tap(Key.D);
                Assert.AreEqual((RunScreen.Title, writes, 1), (View.Screen, _files.RunWrites, View.Title.Profile.ForfeitCount), "정산은 한 번이다");
            }
            finally
            {
                if (added != null) InputSystem.RemoveDevice(added);
            }
        }

        bool InvokeWantsToQuit()
        {
            var method = _controller.GetType().GetMethod("OnWantsToQuit", Hidden);
            Assert.NotNull(method, "RunScreenController에 OnWantsToQuit 종료 수명주기 처리기가 없다");
            return (bool)method.Invoke(_controller, null);
        }

        [UnityTest]
        public IEnumerator WindowClose_InBattle_DefersQuitOnce_ClosesSession_AndBlocksLateCallbacks()
        {
            int quitCalls = 0;
            Set("QuitApplication", (Action)(() => quitCalls++));
            yield return EnterBattle();
            var battleSession = Session.Battle;
            var oldView = BattleView;
            var finish = (Action)oldView.GetType().GetField("OnBattleFinished", Hidden).GetValue(oldView);
            string runId = View.Run.RunId;
            int writes = _files.RunWrites;

            // 첫 OS 창 닫기(WM_CLOSE): WndProc 밖 다음 Update의 Application.Quit로 넘기며 세션을 정리한다.
            Assert.IsFalse(InvokeWantsToQuit(), "첫 OS 창 닫기는 다음 프레임 Application.Quit로 한 번 넘겨야 한다");
            Assert.AreEqual(0, quitCalls, "wantsToQuit 반환 전에는 Application.Quit을 바로 부르지 않아야 한다");
            Assert.IsTrue(battleSession.IsClosed, "종료 시작 시 활성 전투 세션이 닫혀야 한다");

            // 다음 프레임 전 중복 창 닫기 요청도 WndProc 안에서 바로 종료하지 않고 무시한다.
            Assert.IsFalse(InvokeWantsToQuit(), "다음 Update 전 중복 WM_CLOSE도 보류되어야 한다");

            // 종료 예약 후 늦은 전투 완료 콜백은 정산·저장을 건드리지 않으며, 다음 Update에서 Application.Quit이 1회 호출된다.
            finish();
            yield return Settle();
            Assert.AreEqual(1, quitCalls, "다음 Update 프레임에서 Application.Quit이 정확히 한 번 호출되어야 한다");
            Assert.AreEqual(writes, _files.RunWrites, "종료 중 늦은 전투 완료 콜백이 저장을 바꿨다");
            Assert.IsNull(GameObject.Find("BattleScreen"), "종료 중 새 전투 화면이 열렸다");

            // 메인 루프 Application.Quit 단계의 wantsToQuit는 정상 종료를 허용한다.
            Assert.IsTrue(InvokeWantsToQuit(), "예약된 메인 루프 종료는 정상 진행되어야 한다");
            Assert.AreEqual(1, quitCalls, "종료 요청이 중복 호출되지 않아야 한다");

            // 새 컨트롤러로 공식 이어하기 시 동일 런·전투 시작 체크포인트로 복원된다.
            Close();
            yield return Launch();
            Assert.AreEqual(RunScreen.Title, View.Screen);
            Assert.IsTrue(View.Title.CanContinue);
            yield return Press("ContinueRun");
            Assert.AreEqual(RunScreen.Battle, View.Screen);
            Assert.AreEqual(runId, View.Run.RunId);
        }

        [UnityTest]
        public IEnumerator WindowClose_WhileSaving_WaitsForInFlightSave_ThenCompletesQuitOnce()
        {
            int quitCalls = 0;
            Set("QuitApplication", (Action)(() => quitCalls++));
            yield return StartRun();
            int writesBefore = _files.RunWrites;
            _files.DelayMilliseconds = 350;

            Named("Node_1").onClick.Invoke();
            yield return null;
            Assert.IsTrue(Get<bool>("Busy"), "지연 저장이 진행 중이어야 한다");

            // 저장 진행 중 창 닫기(중복 포함): 저장이 끝날 때까지 Application.Quit를 보류한다.
            Assert.IsFalse(InvokeWantsToQuit());
            Assert.IsFalse(InvokeWantsToQuit());
            Assert.AreEqual(0, quitCalls, "저장 완료 전에 종료가 호출되면 안 된다");

            yield return Settle();
            Assert.Greater(_files.RunWrites, writesBefore, "진행 중이던 저장이 완료되어야 한다");
            Assert.AreEqual(1, quitCalls, "저장 완료 직후 종료가 한 번 호출되어야 한다");
            Assert.IsNull(GameObject.Find("BattleScreen"), "종료 확정 후 새 전투 화면이 열리면 안 된다");
            Assert.IsTrue(InvokeWantsToQuit(), "저장 완료 후 예약된 종료는 즉시 허용되어야 한다");
        }

        [UnityTest]
        public IEnumerator MenuQuit_WhenIdle_AllowsImmediateQuit_AndIsIdempotent()
        {
            int quitCalls = 0;
            Set("QuitApplication", (Action)(() => quitCalls++));
            yield return Press("QuitGame");
            yield return Press("ConfirmAccept");
            Assert.AreEqual(1, quitCalls, "공식 메뉴 종료는 Application.Quit를 한 번 호출해야 한다");
            Assert.IsTrue(InvokeWantsToQuit(), "공식 메뉴 종료는 추가 지연 없이 즉시 허용되어야 한다");
            Assert.AreEqual(1, quitCalls);
        }

        [UnityTest]
        public IEnumerator Shutdown_RejectsFurtherCommands_AndCleansUpOnDestroy()
        {
            int quitCalls = 0;
            Set("QuitApplication", (Action)(() => quitCalls++));
            yield return StartRun();
            int writes = _files.RunWrites;

            Assert.IsFalse(InvokeWantsToQuit());
            Assert.AreEqual(0, quitCalls);

            // 종료 상태에서는 추가 진행 입력이 수락되지 않으며, 다음 Update에서 종료가 1회 호출된다.
            Named("Node_1").onClick.Invoke();
            yield return Settle();
            Assert.AreEqual(1, quitCalls);
            Assert.AreEqual(writes, _files.RunWrites);
            Assert.IsNull(GameObject.Find("BattleScreen"));

            // 파괴 시 중복 호출·예외 없이 정리된다.
            Close();
            yield return null;
            Assert.IsNull(GameObject.Find("RunScreens"));
        }
    }
}
