using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DarkLegion.Core;
using NUnit.Framework;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.TestTools;

namespace DarkLegion.Tests.PlayMode
{
    /// <summary>IMP-057A (#245): 런 결과와 프로필 화면 (RC-UI26). 정산 규칙은 IMP-034A/B·048·057B 시험이 맡는다.</summary>
    [Category("IMP_057A")]
    public sealed class Imp057aResultProfilePlayModeTests : RunScreenPlayModeBase
    {
        static string Focused => EventSystem.current.currentSelectedGameObject == null ? null : EventSystem.current.currentSelectedGameObject.name;
        string ProfileFile => Path.Combine(_dir, "official_profile_v3.json");

        void AssertResult(string title, RunOutcome outcome)
        {
            var run = View.Receipt.Snapshot;
            Assert.AreEqual((RunScreen.Result, outcome), (View.Screen, run.Outcome));
            StringAssert.Contains(title, Text("ResultTitle"), run.DefeatCause.ToString());
            Assert.IsTrue(HasText("완료 노드 " + run.CompletedNodeCount + " ") && HasText("처치 " + run.EnemyKillCount));
            Assert.AreEqual(run.FinalRelicIds.Count, Buttons("Relic_").Length);
            Assert.AreEqual("ResultToTitle", Focused);
            AssertTextFits();
        }

        IEnumerator Forfeit()
        {
            yield return Tap(Key.Escape);
            yield return Press("OpenForfeit");
            yield return Press("ConfirmAccept");
        }

        [UnityTest]
        public IEnumerator Forfeit_BeforeAnyNode_ShowsNothingNew_AndReturnsWithEnter()
        {
            yield return StartRun();
            yield return Forfeit();
            AssertResult("런 포기", RunOutcome.Forfeit);
            Assert.IsTrue(HasText("들어간 칸 없음") && HasText("쓰러뜨린 보스: 없음"));
            Assert.AreEqual("없음", Text("ResultNews"));

            yield return Tap(Key.Escape);
            Assert.AreEqual(RunScreen.Result, View.Screen, "결과에서 Esc는 아무 일도 하지 않는다");
            Assert.IsNull(Named("ResumeGame"));
            yield return Tap(Key.D);
            Assert.AreEqual(View.Receipt.Snapshot.FinalDeck.Count, Buttons("Card_").Length);
            AssertTextFits();
            yield return Tap(Key.Escape);
            yield return Tap(Key.Enter);
            Assert.AreEqual(RunScreen.Title, View.Screen);
            Assert.IsTrue(Named("NewRun").interactable);
        }

        [UnityTest]
        public IEnumerator Defeat_ShowsWhetherHpOrDeckRanOut([Values] bool deck)
        {
            yield return StartRun();
            if (deck)
            {
                yield return AdvanceTo(v => v.Screen == RunScreen.Map && v.Run.NodeKind == NodeKind.Event);
                Run.NodeEventIds[Run.CurrentNodeId] = "EVT_BLOOD_ALTAR";
                foreach (var card in Run.Deck.Skip(1).ToList()) Run.RemoveCard(card);
                int last = Run.Deck[0].InstanceId;
                Assert.IsTrue(Session.EnterNode());
                Session.SelectEvent(new OfficialEventRequest { Option = 2, RemoveInstanceId = last });
                Assert.IsTrue(Session.ConfirmEventLethal(Session.ReadModel.CaptureSnapshot().EventScreen.LethalGeneration));
            }
            else
            {
                yield return AdvanceTo(v => v.Screen == RunScreen.Battle);
                var ctx = Session.Battle.Context;
                ctx.ExecuteJudgment(new JudgmentInputRecord("Imp057A", ctx.Player.EntityId), c => c.Queue.EnqueueMain(new DamageAction
                {
                    Source = c.Enemies.First(x => !x.IsDead), Target = c.Player, BaseDamage = 9999, IgnoreShield = true, IgnoreDefense = true
                }), JudgmentInputKind.System);
                Assert.IsTrue(Session.FinishBattle());
            }
            Redraw();
            yield return Settle();
            AssertResult(deck ? "영구 런 덱 0장" : "플레이어 HP 0", RunOutcome.Defeat);
        }

        static string Text(string name) => Object.FindObjectsByType<TMP_Text>(FindObjectsSortMode.None).First(t => t.name == name).text;
        static string Cell(string row, int column) => GameObject.Find(row).transform.GetComponentsInChildren<TMP_Text>().First(t => t.name == "Cell_" + column).text;
        static string Body(string row) => GameObject.Find(row).transform.GetComponentsInChildren<TMP_Text>().First(t => t.name == "Body").text;

        /// <summary>네 클래스를 차례로 이겨 새 해금·도전과제가 그 런의 결과에만 나오고 프로필이 저장 내용과 같은지 본다.</summary>
        [UnityTest]
        [Timeout(300000)]
        public IEnumerator FourVictories_ShowOnlyWhatEachRunOpened_AndProfileMatchesTheSave()
        {
            var next = new Dictionary<string, string> { ["NEC"] = "새 클래스: ", ["ELE"] = "새 클래스: ", ["BEA"] = "새 클래스: ", ["HOL"] = "신성" };
            foreach (string id in next.Keys)
            {
                yield return StartRun(id);
                yield return AdvanceTo(v => v.Screen == RunScreen.Result);
                AssertResult("승리", RunOutcome.Victory);
                Assert.AreEqual(5, View.Receipt.Snapshot.BossKills.Count);
                Assert.IsTrue(HasText("5층 9번까지 도달"));
                string news = Text("ResultNews");
                Assert.AreEqual(id == "HOL", news.Contains("현재 플레이"), "NEU는 기록만 알린다: " + news);
                Assert.AreEqual(id != "HOL", news.Contains("새 클래스: "));
                Assert.AreEqual(id == "NEC" ? 2 : 0, news.Split('\n').Count(l => l.StartsWith("도전과제: ")), "도전과제는 처음 한 번만");
                yield return Press("ResultToTitle");
            }

            var profile = View.Title.Profile;
            string saved = File.ReadAllText(ProfileFile);
            yield return Press("OpenProfile");
            AssertTextFits();
            foreach (string id in next.Keys) Assert.AreEqual("클리어 1회", Body("ProfileClass_" + id));
            StringAssert.StartsWith("✓", Body("ProfileClass_NEU"));
            yield return Tap(Key.Tab);
            AssertTextFits();
            Assert.AreEqual(("4", "180", profile.TotalPerformance.EnemyKillCount.ToString(), "20"),
                (Cell("RecordTotal", 1), Cell("RecordTotal", 2), Cell("RecordTotal", 4), Cell("RecordTotal", 5)));
            StringAssert.StartsWith("마지막 런: 승리 · 완료 노드 45", Text("RecordLast"));
            yield return Tap(Key.Tab);
            AssertTextFits();
            Assert.AreEqual(2, Object.FindObjectsByType<TMP_Text>(FindObjectsSortMode.None).Count(t => t.text.StartsWith("✓ 달성")));
            CollectionAssert.AreEquivalent(profile.AchievementIds, new[] { "ACH_CLEAR_F1", "ACH_CLEAR_F5" }.Where(a => GameObject.Find("Achievement_" + a) != null));
            Assert.IsTrue(HasText("10종은 준비 중"));
            yield return Tap(Key.Tab);
            Assert.NotNull(GameObject.Find("ProfileClass_NEC"), "탭은 돌아온다");
            yield return Tap(Key.Escape);
            Assert.NotNull(Named("NewRun"));
            Assert.AreEqual(saved, File.ReadAllText(ProfileFile), "조회는 저장을 바꾸지 않는다");
        }

        [UnityTest]
        public IEnumerator NewProfile_ShowsEmptyRecords_WithoutCreatingAFile()
        {
            yield return Press("OpenProfile");
            AssertTextFits();
            Assert.AreEqual("클리어 0회", Body("ProfileClass_NEC"));
            StringAssert.StartsWith("잠김", Body("ProfileClass_ELE"));
            Assert.IsFalse(Body("ProfileClass_NEU").Contains("✓"));
            yield return Press("ProfileTab_1");
            AssertTextFits();
            Assert.AreEqual(("0", "00:00"), (Cell("RecordTotal", 1), Cell("RecordTotal", 3)));
            Assert.IsTrue(HasText("아직 끝낸 런이 없습니다"));
            yield return Press("ProfileTab_2");
            AssertTextFits();
            Assert.IsFalse(HasText("✓"));
            foreach (string word in new[] { "소울", "시길", "Soul", "Sigil", "구매", "도감" }) Assert.IsFalse(HasText(word), word);
            Assert.IsFalse(File.Exists(ProfileFile));
        }

        [UnityTest]
        public IEnumerator DamagedProfile_SaysItCannotBeRead_AndKeepsTheFile()
        {
            Close();
            File.WriteAllText(ProfileFile, "{broken");
            yield return Launch();
            Assert.IsFalse(Named("NewRun").interactable);
            yield return Press("OpenProfile");
            Assert.AreEqual(RunErrorKind.ProfileUnreadable, View.Error?.Kind);
            Assert.IsTrue(HasText("프로필을 읽을 수 없습니다"));
            yield return Press("ErrorToTitle");
            Assert.IsNull(View.Error);
            Assert.NotNull(GameObject.Find("ProfileUnreadable"), "오류 창을 닫아도 읽을 수 없다는 표시가 남는다");
            AssertTextFits();
            yield return Press("ProfileTab_1");
            Assert.NotNull(GameObject.Find("ProfileUnreadable"));
            yield return Press("ProfileClose");
            Assert.AreEqual("{broken", File.ReadAllText(ProfileFile));
        }

        [UnityTest]
        public IEnumerator SlowSettlement_ShowsProgress_ThenTheResultOnce()
        {
            yield return StartRun();
            _files.DelayMilliseconds = 700;
            yield return Tap(Key.Escape);
            yield return Press("OpenForfeit");
            Named("ConfirmAccept").onClick.Invoke();
            bool settling = false;
            while (Get<bool>("Busy")) { settling |= HasText("정산하는 중"); yield return null; }
            _files.DelayMilliseconds = 0;
            yield return Settle();
            Assert.IsTrue(settling);
            Assert.AreEqual(RunScreen.Result, View.Screen);

            Close();
            yield return Launch();
            Assert.AreEqual((RunScreen.Title, RunSlotState.Empty, 1), (View.Screen, View.Title.Slot, View.Title.Profile.ForfeitCount), "다시 켜도 한 번만 반영된다");
            Assert.AreEqual(RunOutcome.Forfeit, View.Title.LastRunOutcome);
        }
    }
}
