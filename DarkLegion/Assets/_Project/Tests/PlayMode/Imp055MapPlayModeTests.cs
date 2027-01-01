using System.Collections;
using System.IO;
using System.Linq;
using DarkLegion.Core;
using NUnit.Framework;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace DarkLegion.Tests.PlayMode
{
    /// <summary>IMP-055 (#242): 9칸 맵, 런 덱 조회, 층 이동 표시 (RC-UI21).</summary>
    [Category("IMP_055")]
    public sealed class Imp055MapPlayModeTests : RunScreenPlayModeBase
    {
        string RunFile => Path.Combine(_dir, OfficialRunCheckpointStore.FileName);

        [UnityTest]
        public IEnumerator Map_ShowsOneFloor_WithTheOfficialKinds_AndOnlyTheCurrentNodeOpen()
        {
            yield return StartRun();
            AssertTextFits();
            var nodes = View.Run.FloorNodes;
            Assert.AreEqual(9, nodes.Count);
            foreach (var node in nodes)
            {
                var button = Named("Node_" + node.Node);
                Assert.AreEqual(node.Node == 1, button.interactable, node.Node.ToString());
                if (node.Node == 1) continue;
                button.onClick.Invoke();
            }
            Assert.IsNull(Named("Node_10"), "한 층만 보인다");
            Assert.IsTrue(HasText("1층 · 죽음의 지하묘지") && HasText("진행 0/45") && HasText("HP 80/80"));
            StringAssert.Contains("▶ 현재", Named("Node_1").GetComponentInChildren<TMP_Text>().text);
            foreach (var node in nodes.Where(n => n.Node != 1))
                StringAssert.Contains("잠김", Named("Node_" + node.Node).GetComponentInChildren<TMP_Text>().text);
            Assert.AreEqual(0, View.Run.CompletedNodes);
            Assert.AreEqual(45, View.Run.TotalNodes);
            Assert.AreEqual("Node_1", EventSystem.current.currentSelectedGameObject.name);
        }

        [UnityTest]
        public IEnumerator Deck_OpensWithD_ScrollsWithTheKeyboard_AndChangesNothing()
        {
            yield return StartRun();
            byte[] before = File.ReadAllBytes(RunFile);
            yield return Tap(Key.D);
            AssertTextFits();
            Assert.AreEqual(View.Run.Deck.Count, Buttons("Card_").Length);
            yield return Tap(Key.Enter);
            yield return Tap(Key.Space);
            Assert.AreEqual(RunScreen.Map, View.Screen, "뒤 화면으로 들어가지 않는다");
            yield return Tap(Key.Escape);
            Assert.IsNull(Named("CardsClose"));
            Assert.IsNull(Named("ResumeGame"), "일시정지가 같이 열리지 않는다");
            Assert.AreEqual("Node_1", EventSystem.current.currentSelectedGameObject.name);
            CollectionAssert.AreEqual(before, File.ReadAllBytes(RunFile));
        }

        /// <summary>맵에서 연 일시정지 창의 버튼은 그 자리에서 마우스를 실제로 받는다.</summary>
        [UnityTest]
        public IEnumerator Pause_OnTheMap_TakesTheMouse()
        {
            yield return StartRun();
            yield return Tap(Key.Escape);
            foreach (var name in new[] { "ResumeGame", "PauseDeck", "PauseSettings", "OpenForfeit", "PauseToTitle" })
            {
                var corners = new Vector3[4];
                ((RectTransform)Named(name).transform).GetWorldCorners(corners);
                var hits = new System.Collections.Generic.List<RaycastResult>();
                EventSystem.current.RaycastAll(new PointerEventData(EventSystem.current) { position = (corners[0] + corners[2]) / 2f }, hits);
                var top = hits.Count == 0 ? null : ExecuteEvents.GetEventHandler<IPointerClickHandler>(hits[0].gameObject);
                Assert.AreEqual(name, top == null ? null : top.name, string.Join(" > ", hits.Select(h => h.gameObject.name + "@" + h.sortingOrder)));
            }
        }

        [UnityTest]
        public IEnumerator Deck_CanBeReadWhilePaused_InBattle()
        {
            yield return EnterBattle();
            yield return Tap(Key.Escape);
            yield return Press("PauseDeck");
            Assert.AreEqual(View.Run.Deck.Count, Buttons("Card_").Length);
            yield return Tap(Key.Escape);
            Assert.NotNull(Named("ResumeGame"));
            Assert.IsTrue(Session.Battle.Paused);
        }

        [UnityTest]
        public IEnumerator PickingCards_RespectsTheLimits_AndTheBlockedReason()
        {
            yield return StartRun();
            int[] picked = null;
            OpenPick(View.Run.Deck.Select(c => c.InstanceId).ToArray(), View.Run.Deck[2].InstanceId, keys => picked = keys);
            var ids = View.Run.Deck.Select(c => c.InstanceId).ToArray();
            Assert.IsFalse(Named("CardsAccept").interactable);
            Named("Card_" + ids[2]).onClick.Invoke();
            Assert.IsFalse(Named("CardsAccept").interactable, "막힌 카드는 고를 수 없다");
            Named("Card_" + ids[0]).onClick.Invoke();
            Named("Card_" + ids[1]).onClick.Invoke();
            Assert.IsTrue(HasText("1/1"));
            yield return Tap(Key.Enter);
            CollectionAssert.AreEqual(new[] { ids[1] }, picked);
        }

        [UnityTest]
        public IEnumerator BossVictory_ShowsTheFloorMove_ThenTheNextFloor()
        {
            yield return StartRun();
            // 화면 뒤의 세션을 직접 진행해 1층 보스 보상 직전에서 화면으로 돌아온다.
            for (int guard = 0; guard < 40 && !(View.Run.Node == 9 && View.Screen == RunScreen.Reward); guard++) Advance();
            Assert.AreEqual((1, 9, RunScreen.Reward), (View.Run.Floor, View.Run.Node, View.Screen));
            // 아홉 칸을 한 프레임에 진행한 시간이 층 이동 표시 시간(2.5초)에 들어가지 않게 프레임을 넘긴다.
            yield return null;
            Assert.IsTrue(Session.ConfirmReward(null));
            Redraw();
            yield return null;
            Assert.IsTrue(HasText("2층 · 타락한 숲") && HasText("→ " + View.Run.MaxHp));
            AssertTextFits();
            Named("Node_1").onClick.Invoke();
            yield return null;
            Assert.AreEqual(RunScreen.Map, View.Screen, "전환 중 입력 무시");
            float until = Time.realtimeSinceStartup + 6f;
            while (GameObject.Find("FloorMove") != null && Time.realtimeSinceStartup < until) yield return null;
            Assert.IsNull(GameObject.Find("FloorMove"), "저절로 닫힌다");
            yield return Press("Node_1");
            Assert.AreEqual((2, RunScreen.Battle), (View.Run.Floor, View.Screen));
        }
    }
}
