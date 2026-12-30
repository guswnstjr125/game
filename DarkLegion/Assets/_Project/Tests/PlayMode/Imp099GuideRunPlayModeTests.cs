using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using DarkLegion.Core;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace DarkLegion.Tests.PlayMode
{
    /// <summary>
    /// IMP-099 (#395): 안내 20종이 정상 진행에서 스스로 뜨는지 본다 (DC-CLS-06). 화면 입력만으로 클래스마다 런을 하고,
    /// 안내를 직접 여는 내부 함수는 부르지 않는다. 같은 시드와 입력을 안내를 끈 채 되풀이해 런 결과가 같은지도 견준다.
    /// </summary>
    public sealed partial class OfficialRunSmokePlayModeTests
    {
        /// <summary>안내를 읽으며 진행한다. 다른 시험에서는 null이라 아무 일도 하지 않는다.</summary>
        List<string> _guides;
        List<string> _trace;
        List<string> _guideProblems;

        /// <summary>안내 조건이 되는 카드가 덱에 없으면 제시된 후보에서 먼저 고른다. 안내를 켰는지와는 상관없다.</summary>
        int Wanted(string id)
        {
            if (_trace == null || id == null || View.Run == null) return 0;
            bool Lacks(Func<CardInputType, bool> type) => type(CardInputFlow.TypeOf(Card(id))) && !View.Run.Deck.Any(c => type(CardInputFlow.TypeOf(Card(c.CardId))));
            return _starter == "RD17-S02" && Lacks(t => t == CardInputType.Fusion) || _starter == "RD17-S03" && Lacks(t => t == CardInputType.Trap) || _starter == "RD17-S04" && Lacks(t => t == CardInputType.Revive) ? 30 : 0;
        }

        CardDefinition Card(string id) => GuideOfficial.Cards.Get(id);
        OfficialProductCatalog GuideOfficial => (OfficialProductCatalog)ControllerType.GetProperty("Official", AnyMember).GetValue(_controller);
        const System.Reflection.BindingFlags AnyMember = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public;
        Imp099ScreenContract GuideContract => new Imp099ScreenContract((UiDisplayText)ControllerType.GetProperty("Display", AnyMember).GetValue(_controller), GuideOfficial);

        /// <summary>다음 입력을 넣기 전에 상태를 적고, 떠 있는 안내를 모두 읽는다.</summary>
        IEnumerator BeforeInput(string next)
        {
            if (_trace == null) yield break;
            if (Named("GuideShow") != null)
            {
                Assert.IsNotNull(_guides, "안내를 껐는데 묻는다");
                yield return Point("GuideShow");
            }
            for (int guard = 0; guard < 25 && Get<string>("ShownGuide") != null; guard++)
            {
                Assert.IsNotNull(_guides, "안내를 껐는데 뜬다: " + Get<string>("ShownGuide"));
                yield return ReadGuide(Get<string>("ShownGuide"));
            }
            Assert.IsNull(Get<string>("ShownGuide"));
            _trace.Add(next + " · " + State());
        }

        string State()
        {
            var run = View.Run;
            string text = View.Screen.ToString();
            if (run != null) text += " " + run.NodeId + " " + run.Hp + "/" + run.MaxHp + " " + run.Gold + " " + string.Join(",", run.Deck.Select(c => c.CardId)) + " " + string.Join(",", run.Relics) + " " + string.Join(",", run.NodeBuffs.Select(b => b.DefinitionId + b.RemainingNodes));
            if (Session.Battle == null) return text;
            var snap = Session.Battle.Capture();
            return text + " | " + snap.Turn + " " + snap.Hp + "+" + snap.PlayerShield + " c" + snap.Crystal + " " + string.Join(",", snap.Hand.Select(c => c.InstanceId + ":" + c.Cost)) + " "
                + string.Join(",", snap.Allies.Concat(snap.Enemies).Concat(new[] { snap.Boss }).Where(s => s != null && s.Occupied).Select(s => s.DataId + s.Hp + "/" + s.Atk + "/" + s.Def + "/" + s.Shield + "/" + s.AttacksLeft)) + " " + snap.DrawCount + "/" + snap.DiscardCount + "/" + snap.ExhaustCount;
        }

        /// <summary>안내가 뜬 까닭이 상세 설계 §6.4.1의 조건 그대로인지. 제품의 조건 코드를 부르지 않고 화면 상태로 다시 잰다.</summary>
        bool Due(string id)
        {
            if (id == "T10") return View.Screen == RunScreen.Map;
            if (id == "T09") return View.Screen == RunScreen.Reward;
            if (id == "T11") return View.Screen == RunScreen.Rest;
            if (id == "T12") return View.Screen == RunScreen.Shop;
            if (View.Screen != RunScreen.Battle) return false;
            var snap = Session.Battle.Capture();
            int ready = snap.Allies.Count(a => a.Occupied && a.Readiness == AttackReadiness.Ready && a.AttacksLeft > 0);
            bool Held(params CardInputType[] types) => snap.Hand.Any(c => types.Contains(CardInputFlow.TypeOf(Card(c.CardId))));
            switch (id)
            {
                case "T01": return snap.PlayableCards > 0;
                case "T02": return snap.DiscardCount + snap.ExhaustCount > 0 || snap.Allies.Any(a => a.Occupied) || snap.Traps.Length > 0;
                case "T03": return snap.Allies.Any(a => a.Occupied);
                case "T04": return snap.Enemies.Any(e => e.Occupied) || snap.Boss != null;
                case "T05": return ready > 0;
                case "T06": return _guides.Contains("T05") && (ready >= 2 || ready > 0 && snap.Turn >= 2);
                case "T07": return snap.PlayableCards == 0 && snap.AttacksLeft == 0;
                case "T08": return snap.Enemies.Any(e => e.Occupied && e.Statuses.Any(s => s.TextKey == StatusView.TauntTextKey));
                case "T13": return snap.BossBattle && snap.Boss.Hp > 0;
                case "T14": return Held(CardInputType.Trap);
                case "C-NEC-1": return Held(CardInputType.Sacrifice, CardInputType.SacrificeEnemy, CardInputType.SacrificeReserve, CardInputType.OptionalSacrifice);
                case "C-ELE-1": return Held(CardInputType.AllyElement);
                case "C-ELE-2": return Held(CardInputType.Fusion);
                case "C-BEA-1": return snap.Allies.Any(a => a.Occupied && a.Evolution != null);
                case "C-HOL-1": return Held(CardInputType.Revive) && Session.Battle.Context.ReviveCandidates().Count > 0;
                case "C-HOL-2": return snap.Hand.Any(c => c.Heals);
                default: return false;
            }
        }

        /// <summary>안내가 가리켜야 하는 화면 요소. 없으면 화면 전체 안내다.</summary>
        string Pointed(string id)
        {
            if (id == "T10") return "Node_" + View.Run.Node;
            if (Session.Battle == null) return null;
            var snap = Session.Battle.Capture();
            string Held(params CardInputType[] types) => "Card_" + (Array.FindIndex(snap.Hand, c => types.Contains(CardInputFlow.TypeOf(Card(c.CardId)))) + 1);
            switch (id)
            {
                case "T01": return "Card_1";
                case "T02": return "Crystal";
                case "T03": case "T05": return "Ally_" + (Array.FindIndex(snap.Allies, a => a.Occupied) + 1);
                case "T04": return "Intent_" + (Array.FindIndex(snap.Enemies, e => e.Occupied) + 1);
                case "T06": return "AutoAttack";
                case "T07": return "EndTurn";
                case "T08": return "Enemy_" + (Array.FindIndex(snap.Enemies, e => e.Occupied && e.Statuses.Any(s => s.TextKey == StatusView.TauntTextKey)) + 1);
                case "T13": return "Boss";
                case "T14": return Held(CardInputType.Trap);
                case "C-NEC-1": return Held(CardInputType.Sacrifice, CardInputType.SacrificeEnemy, CardInputType.SacrificeReserve, CardInputType.OptionalSacrifice);
                case "C-ELE-1": return Held(CardInputType.AllyElement);
                case "C-ELE-2": return Held(CardInputType.Fusion);
                case "C-BEA-1": return "Ally_" + (Array.FindIndex(snap.Allies, a => a.Occupied && a.Evolution != null) + 1);
                case "C-HOL-1": return Held(CardInputType.Revive);
                case "C-HOL-2": return "Card_" + (Array.FindIndex(snap.Hand, c => c.Heals) + 1);
                default: return null;
            }
        }

        /// <summary>화면에 보이는 모든 글. 고르기와 새 창은 여기에 드러난다.</summary>
        internal static string Shown() => string.Join("\n", UnityEngine.Object.FindObjectsByType<TMPro.TMP_Text>(FindObjectsSortMode.None).Select(t => t.transform.parent.name + "/" + t.name + " " + t.text).OrderBy(t => t, StringComparer.Ordinal));

        static Rect WorldRect(string name)
        {
            var corners = new Vector3[4];
            var rect = Find(name);
            Assert.NotNull(rect, name);
            rect.GetWorldCorners(corners);
            return Rect.MinMaxRect(corners[0].x, corners[0].y, corners[2].x, corners[2].y);
        }

        IEnumerator ReadGuide(string id)
        {
            string where = id + " · " + Where();
            CollectionAssert.DoesNotContain(_guides, id, "한 번 본 안내가 다시 뜬다 · " + where);
            Assert.IsFalse(new AppSettingsStore(_dir).Current.TutorialSeen.Contains(id), where);
            Assert.IsTrue(Due(id), "조건이 아닌데 뜬다 · " + where);
            _guideProblems.AddRange(Imp099ScreenAudit.Run("OVL-04 정상 발생 " + where, GuideContract.Guide(id)));
            string pointed = Pointed(id);
            if (pointed != null)
            {
                Rect frame = WorldRect("GuideTarget"), item = WorldRect(pointed), bubble = WorldRect("GuideBubble");
                Assert.IsTrue(frame.Contains(item.center) && frame.xMin <= item.xMin + 1f && frame.xMax >= item.xMax - 1f && frame.yMin <= item.yMin + 1f && frame.yMax >= item.yMax - 1f, "강조 틀이 " + pointed + "을(를) 감싸지 않는다 · " + where + " " + frame + " " + item);
                Assert.IsFalse(bubble.Overlaps(item), "말풍선이 가리키는 것을 덮는다 · " + where);
            }

            // 진행 입력을 막는다: 키와, 가리키는 자리의 클릭.
            string before = State(), shown = Shown();
            foreach (var key in new[] { Key.Space, Key.A, Key.Digit1, Key.S, Key.X }) yield return Tap(key);
            foreach (string name in new[] { pointed, View.Run == null ? null : "Node_" + View.Run.Node, "RewardConfirm", "RewardSkip", "RewardCard_1", "ShopSlot_1", "ShopRemove", "ShopLeave", "Rest_1", "Rest_2", "EndTurn", "Card_1", "Ally_1" })
            {
                var rect = name == null ? null : Find(name);
                if (rect == null) continue;
                var data = new PointerEventData(EventSystem.current) { position = Center(rect), button = PointerEventData.InputButton.Left };
                var hits = new List<RaycastResult>();
                EventSystem.current.RaycastAll(data, hits);
                var top = hits.Count == 0 ? null : ExecuteEvents.GetEventHandler<IPointerClickHandler>(hits[0].gameObject);
                if (top == null || top.name.StartsWith("Guide", StringComparison.Ordinal)) continue;
                ExecuteEvents.Execute(top, data, ExecuteEvents.pointerClickHandler);
                yield return Settle();
                Assert.AreEqual(shown, Shown(), "안내 중에 " + name + "이(가) 눌린다 · " + where);
            }
            Assert.AreEqual((id, before), (Get<string>("ShownGuide"), State()), "안내 중에 진행된다 · " + where);

            // 닫는 방법 네 가지를 돌아가며 쓴다.
            _guides.Add(id);
            Debug.Log("[IMP-099] 안내 " + where + " · 강조 " + (pointed ?? "없음") + " · 닫기 " + _guides.Count % 4);
            switch (_guides.Count % 4)
            {
                case 0: yield return Point("GuideClose"); break;
                case 1: yield return Tap(Key.Enter); break;
                case 2: yield return Point("GuideNext"); break;
                default: yield return Tap(Key.Escape); break;
            }
            Assert.AreNotEqual(id, Get<string>("ShownGuide"), where);
            Assert.IsNull(Named("ResumeGame"), "Esc가 일시정지까지 열지 않는다 · " + where);
            Assert.AreEqual(before, State(), "닫는 입력이 런을 바꾸지 않는다 · " + where);
            CollectionAssert.IsSubsetOf(_guides, new AppSettingsStore(_dir).Current.TutorialSeen, "본 기록을 바로 저장한다 · " + where);
        }

        IEnumerator Restart(bool guides)
        {
            Close();
            foreach (string file in System.IO.Directory.GetFiles(_dir)) System.IO.File.Delete(file);
            if (_startProfile != null) System.IO.File.WriteAllText(System.IO.Path.Combine(_dir, OfficialProfileFileStore.FileName), _startProfile);
            new AppSettingsStore(_dir).Update(s => { s.TutorialOffered = false; s.TutorialEnabled = guides; });
            _trace = new List<string>();
            _guides = guides ? new List<string>() : null;
            _guideProblems = new List<string>();
            yield return Launch();
        }

        string _startProfile;

        /// <summary>앞 클래스 런을 이겨 이 클래스를 실제 정산으로 연다. 두 런이 같은 프로필에서 시작한다.</summary>
        IEnumerator Open(string classId)
        {
            var order = new[] { "NEC", "ELE", "BEA", "HOL" };
            foreach (string id in order.Take(Array.IndexOf(order, classId)))
            {
                yield return StartRun(id);
                yield return AdvanceTo(v => v.Screen == RunScreen.Result);
                yield return Press("ResultToTitle");
            }
            string profile = System.IO.Path.Combine(_dir, OfficialProfileFileStore.FileName);
            if (System.IO.File.Exists(profile)) _startProfile = System.IO.File.ReadAllText(profile);
        }

        /// <summary>한 클래스 런을 끝까지 한다. 이기든 지든 결과까지 적는다: 여기서는 승패가 아니라 안내가 결과를 바꾸는지를 본다.</summary>
        IEnumerator GuidedRun(string classId, bool guides)
        {
            yield return Restart(guides);
            yield return Begin(classId);
            yield return PlayUntilResult(true);
            var run = View.Receipt.Snapshot;
            _trace.Add("결과 " + run.ClassId + " " + run.Outcome + " 노드 " + run.CompletedNodeCount + " 처치 " + run.EnemyKillCount + " " + string.Join(",", run.FinalDeck.Select(c => c.InstanceId + ":" + c.CardId)));
        }

        static readonly string[] CommonGuides = { "T01", "T02", "T03", "T04", "T05", "T06", "T07", "T08", "T09", "T10", "T11", "T12", "T13" };

        static string[] ClassGuides(string classId) =>
            classId == "NEC" ? new[] { "C-NEC-1" } : classId == "ELE" ? new[] { "C-ELE-1", "C-ELE-2" } : classId == "BEA" ? new[] { "C-BEA-1", "T14" } : new[] { "C-HOL-1", "C-HOL-2" };

        [Test, Category("IMP_099")]
        public void TwentyGuides_AreAllCoveredByTheFourClasses() =>
            CollectionAssert.AreEquivalent(GuideFlow.Ids, CommonGuides.Concat(new[] { "NEC", "ELE", "BEA", "HOL" }.SelectMany(ClassGuides)));

        [UnityTest, Category("IMP_099"), Timeout(1500000)]
        public IEnumerator Guides_AppearInNormalPlay_AndDoNotChangeTheRun([Values("NEC", "ELE", "BEA", "HOL")] string classId)
        {
            yield return Open(classId);
            yield return GuidedRun(classId, true);
            var on = _trace;
            var seen = _guides;
            var problems = _guideProblems;
            Debug.Log("[IMP-099] " + classId + " 안내 " + seen.Count + "종 정상 발생: " + string.Join(" ", seen) + " · 기록한 입력 " + on.Count + " · " + on.Last());
            CollectionAssert.IsEmpty(CommonGuides.Concat(ClassGuides(classId)).Except(seen), "정상 진행에서 뜨지 않은 안내");

            yield return GuidedRun(classId, false);
            for (int i = 0; i < Math.Min(on.Count, _trace.Count); i++) Assert.AreEqual(on[i], _trace[i], "안내를 켠 런과 끈 런이 갈라진 입력 " + i);
            Assert.AreEqual(on.Count, _trace.Count);
            Assert.AreEqual(0, new AppSettingsStore(_dir).Current.TutorialSeen.Count, "끈 동안 본 기록이 생기지 않는다");
            _trace = null;
            _guides = null;
            Assert.IsTrue(problems.Count == 0, problems.Count + "건\n" + string.Join("\n", problems));
        }
    }

    /// <summary>안내가 떠 있는 동안 전투 밖 화면도 고르기·확인 창·카드 고르기를 받지 않고, 런 덱 조회는 받는다 (DC-CLS-06 입력, §7.2 우선순위).</summary>
    [Category("IMP_099")]
    public sealed class Imp099GuideBlockPlayModeTests : RunScreenPlayModeBase
    {
        [UnityTest]
        public IEnumerator Guide_BlocksChoices_ButNotTheDeck([Values(RunScreen.Reward, RunScreen.Shop, RunScreen.Rest)] RunScreen screen)
        {
            yield return StartRun();
            yield return AdvanceTo(v => v.Screen == screen);
            Close();
            string id = screen == RunScreen.Reward ? "T09" : screen == RunScreen.Shop ? "T12" : "T11";
            new AppSettingsStore(_dir).Update(s => { s.TutorialEnabled = true; s.TutorialSeen.Clear(); });
            yield return Launch();
            yield return Press("ContinueRun");
            Assert.AreEqual((screen, id), (View.Screen, Get<string>("ShownGuide")));
            var names = screen == RunScreen.Reward ? new[] { "RewardCard_1", "RewardCard_2", "RewardSkip" }
                : screen == RunScreen.Shop ? new[] { "ShopSlot_1", "ShopSlot_2", "ShopRemove", "ShopLeave" } : new[] { "Rest_1", "Rest_2" };
            string shown = OfficialRunSmokePlayModeTests.Shown();
            int clicked = 0;
            foreach (string name in names)
            {
                var button = Named(name);
                Assert.NotNull(button, name);
                if (!button.interactable) continue;
                clicked++;
                ExecuteEvents.Execute(button.gameObject, new PointerEventData(EventSystem.current) { button = PointerEventData.InputButton.Left }, ExecuteEvents.pointerClickHandler);
                yield return Settle();
                Assert.AreEqual(shown, OfficialRunSmokePlayModeTests.Shown(), name + "이(가) 안내 중에 눌린다");
            }
            Assert.Greater(clicked, 0);
            yield return Press("OpenDeck");
            Assert.AreNotEqual(shown, OfficialRunSmokePlayModeTests.Shown(), "조회는 받는다");
            yield return Tap(Key.Escape);
            Assert.AreEqual((id, shown), (Get<string>("ShownGuide"), OfficialRunSmokePlayModeTests.Shown()));
            // 닫으면 곧바로 고를 수 있다.
            yield return Press("GuideClose");
            shown = OfficialRunSmokePlayModeTests.Shown();
            yield return Press(names.First(n => Named(n).interactable));
            Assert.AreNotEqual(shown, OfficialRunSmokePlayModeTests.Shown(), "닫은 뒤에는 고를 수 있다");
        }
    }
}
