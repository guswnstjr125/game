using System;
using System.Collections;
using System.Linq;
using DarkLegion.Core;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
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
    }
}
