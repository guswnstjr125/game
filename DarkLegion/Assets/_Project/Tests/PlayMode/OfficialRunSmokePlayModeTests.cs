using System;
using System.Collections;
using System.Collections.Generic;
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
    /// <summary>
    /// NEW-W08-01 (#390) 공식 경로 스모크. 타이틀부터 결과까지 모든 진행을 화면 자리의 클릭과 키로만 한다 (FV-21).
    /// 레거시 제거(IMP-095·IMP-107) 뒤에도 이 시험을 그대로 다시 돌린다.
    /// </summary>
    [Category("W08")]
    public sealed partial class OfficialRunSmokePlayModeTests : RunScreenPlayModeBase
    {
        /// <summary>공식 경로에 나오면 안 되는 레거시 화면.</summary>
        static readonly string[] LegacyViews = { "RunMapView", "ShopScreenView", "EventScreenView", "RestScreenView" };
        const int MaxRounds = 80;

        readonly List<string> _nodes = new List<string>();
        readonly SortedDictionary<string, int> _inputs = new SortedDictionary<string, int>();
        /// <summary>아무것도 하지 않고 턴만 끝낸다 (패배 경로).</summary>
        bool _idle;
        bool _autoUsed;
        int _battles;
        int _usedTopObservations;
        string _starter;

        void CheckStarter(IReadOnlyList<RelicUseView> relics)
        {
            Assert.AreEqual(1, relics.Count(r => r.IsStarter), Where());
            Assert.AreEqual(_starter, relics[0].RelicId, Where());
            Assert.AreEqual(RelicLimitScope.Battle, relics[0].Scope, Where());
        }

        // ===== 화면 입력 =====

        static Vector2 Center(RectTransform rect)
        {
            var corners = new Vector3[4];
            rect.GetWorldCorners(corners);
            return (corners[0] + corners[2]) / 2f;
        }

        static RectTransform Find(string name) =>
            UnityEngine.Object.FindObjectsByType<RectTransform>(FindObjectsSortMode.None).FirstOrDefault(r => r.name == name);

        IEnumerator Click(string name)
        {
            yield return BeforeInput(name);
            yield return Point(name);
        }

        /// <summary>이름이 붙은 자리의 한가운데를 누른다. 다른 것이 가리면 실패한다.</summary>
        IEnumerator Point(string name)
        {
            var rect = Find(name);
            Assert.NotNull(rect, name + " 없음 · " + Where());
            var at = Center(rect);
            var hits = new List<RaycastResult>();
            EventSystem.current.RaycastAll(new PointerEventData(EventSystem.current) { position = at }, hits);
            Assert.IsNotEmpty(hits, name + " 자리에서 받는 것이 없다 · " + Where());
            var target = ExecuteEvents.GetEventHandler<IPointerClickHandler>(hits[0].gameObject);
            Assert.IsTrue(target != null && (target.transform == rect || target.transform.IsChildOf(rect) || rect.IsChildOf(target.transform)),
                name + " 자리를 " + hits[0].gameObject.name + "이(가) 가린다 · " + Where());
            ExecuteEvents.Execute(target, new PointerEventData(EventSystem.current) { button = PointerEventData.InputButton.Left, position = at }, ExecuteEvents.pointerClickHandler);
            string kind = name.Split('_')[0];
            _inputs[kind] = _inputs.TryGetValue(kind, out int n) ? n + 1 : 1;
            yield return Settle();
        }

        string Where() => View.Screen + (View.Run == null ? "" : " " + View.Run.Floor + "층 " + View.Run.Node + "노드")
            + (Session.Battle == null ? "" : " 라운드 " + Session.Battle.Context.Turn) + (Session.Error == null ? "" : " 오류 " + Session.Error.Kind);

        static bool CanPress(string name)
        {
            var button = Named(name);
            return button != null && button.interactable;
        }

        // 화면에 영문으로 남는 것은 수치 이름, 키 이름과 공식 문구의 Post-MVP뿐이다. 그 밖의 영문은 내부 이름이 샌 것이다.
        static readonly HashSet<string> Latin = new HashSet<string> { "HP", "ATK", "DEF", "Enter", "Esc", "Space", "Tab", "Post", "MVP" };

        /// <summary>내부 영문 이름, 폐기된 표시, 누락 문구와 잘린 글자가 없다. 말줄임 칸은 전체를 상세에서 보이므로 넘침으로 보지 않는다 (§7.7).</summary>
        void CheckTexts()
        {
            foreach (var text in UnityEngine.Object.FindObjectsByType<TMP_Text>(FindObjectsSortMode.None))
            {
                StringAssert.DoesNotContain("[MISSING", text.text, text.name + " · " + Where());
                StringAssert.DoesNotContain("융합 충전", text.text, "폐기된 표시 (RD-20 §5.2) · " + Where());
                foreach (System.Text.RegularExpressions.Match word in System.Text.RegularExpressions.Regex.Matches(text.text, "[A-Za-z]{2,}"))
                    Assert.IsTrue(Latin.Contains(word.Value), "영문 이름 " + word.Value + " · " + text.name + ": " + text.text + " · " + Where());
                text.ForceMeshUpdate();
                Assert.IsFalse(text.isTextOverflowing && text.overflowMode != TextOverflowModes.Ellipsis, text.transform.parent.name + "/" + text.name + " 넘침: " + text.text + " · " + Where());
            }
        }

        // ===== 전투 =====

        Component BattleView => GameObject.Find("BattleScreen")?.GetComponent("BattleScreenView");
        T Hold<T>(string field) => (T)BattleView.GetType().GetField(field, Hidden).GetValue(BattleView);

        // E3에서 처음 보이는 카드를 매번 받으면 전열이 부족해진다. 고정 덱을 주입하지 않고
        // 화면에 제시된 후보 중 소환을 우선한다. 이 목록은 스모크의 선호 순서로만 쓴다.
        static int Preference(string id)
        {
            switch (id)
            {
                case "RD15_C_NEC_TP03": case "RD15_C_ELE_TP03": case "RD15_C_BEA_TP03": return 12;
                case "RD15_C_NEC_TP01": case "RD15_C_NEC_TP02": case "RD15_C_ELE_TP01":
                case "RD15_C_ELE_TP02": case "RD15_C_BEA_TP01": case "RD15_C_BEA_TP02":
                case "RD15_C_HOL_TP01": case "RD15_C_HOL_TP02": case "RD15_C_HOL_TP03": return 11;
                case "RD15_C_HOL_NM03": return 8;
                case null: return 0;
            }
            if (!id.Contains("_NM") && !id.Contains("_FS") && !id.EndsWith("_G11", StringComparison.Ordinal)) return 0;
            return id.EndsWith("04", StringComparison.Ordinal) || id.EndsWith("02", StringComparison.Ordinal) ? 8 : 6;
        }

        int? RewardPick(IReadOnlyList<string> options, bool optional)
        {
            int i = Enumerable.Range(0, options.Count).OrderByDescending(k => Preference(options[k]) + Wanted(options[k])).First();
            return optional && Preference(options[i]) + Wanted(options[i]) == 0 ? (int?)null : i;
        }

        bool FocusBoss => !_idle && _starter == "RD17-S01";

        IEnumerator PlayBattle()
        {
            _battles++;
            var battle = Session.Battle;
            Assert.IsTrue(battle.Context.UsesOfficialCombat, "공식 전투 · " + Where());
            var refused = new HashSet<string>();
            int round = 0, checkedRound = 0;
            _autoUsed = false;
            while (Session.Battle == battle && battle.Context.Outcome == BattleOutcome.None)
            {
                var snap = battle.Capture();
                CheckStarter(snap.Relics);
                foreach (var entry in snap.Hand.Where(c => c.TopDirectUsed))
                    Assert.IsFalse(entry.Playable, Where());
                foreach (var entry in snap.DiscardPileEntries.Where(c => c.TopDirectUsed))
                {
                    Assert.AreEqual(entry.Revivable ? "ui.card.top_used_revivable" : "ui.card.top_used_non_revivable",
                        entry.TopStatusTextKey, Where());
                    _usedTopObservations++;
                }
                if (snap.Turn != round)
                {
                    round = snap.Turn;
                    refused.Clear();
                    Assert.Less(round, MaxRounds, "전투가 끝나지 않는다 · " + Where());
                    if (round == 1 || round == 3) CheckTexts();
                }
                if (snap.Choice == BattleChoiceMode.Discard) { yield return Click("Card_" + (Array.FindIndex(snap.Hand, c => c.Selectable) + 1)); continue; }
                if (snap.Turn != checkedRound) { checkedRound = snap.Turn; CheckNoRetiredRules(); }
                if (_idle) { yield return Click("EndTurn"); continue; }
                var preferred = snap.Hand.Where(c => c.Playable && !refused.Contains(c.InstanceId.ToString())
                    && (!FocusBoss || c.Type != CardType.Curse)
                    && (c.Type != CardType.Monster || snap.Allies.Any(a => !a.Occupied) || Preference(c.CardId) > 10))
                    .OrderByDescending(c => Preference(c.CardId)).FirstOrDefault();
                int card = Array.IndexOf(snap.Hand, preferred);
                if (card >= 0)
                {
                    refused.Add(snap.Hand[card].InstanceId.ToString());
                    yield return PlayCard(card);
                    continue;
                }
                var attacker = snap.Allies.FirstOrDefault(a => a.Occupied && a.Readiness == AttackReadiness.Ready && !refused.Contains(a.UnitId));
                // 전투마다 한 번은 전체 자동 공격으로, 나머지는 하나씩 공격한다.
                if (attacker != null && !_autoUsed && snap.AutoAttackBlock == AutoAttackStop.None)
                {
                    _autoUsed = true;
                    yield return Click("AutoAttack");
                    float until = Time.realtimeSinceStartup + 20f;
                    while (BattleView != null && Hold<bool>("_autoActive") && Time.realtimeSinceStartup < until) yield return null;
                    yield return Settle();
                    continue;
                }
                if (attacker != null)
                {
                    var enemy = battle.NextAutoAttack(null).Target;
                    int left = snap.AttacksLeft;
                    var foes = Foes(snap).Where(f => battle.PreviewAttack(attacker.UnitId, f.id)?.Rejection == AttackRejection.None).ToList();
                    if (foes.Count == 0) { refused.Add(attacker.UnitId); continue; }
                    string at = foes.OrderByDescending(f => FocusBoss && f.id == snap.Boss?.UnitId).ThenByDescending(f => enemy != null && f.id == enemy.UnitId).First().box;
                    yield return Click("Ally_" + (Array.IndexOf(snap.Allies, attacker) + 1));
                    yield return Click(at);
                    if (Session.Battle == battle && battle.Context.Outcome == BattleOutcome.None && battle.Capture().AttacksLeft == left) refused.Add(attacker.UnitId);
                    continue;
                }
                yield return Click("EndTurn");
            }
            float end = Time.realtimeSinceStartup + 10f;
            while (View.Screen == RunScreen.Battle && Time.realtimeSinceStartup < end) yield return null;
            yield return Settle();
            Assert.AreNotEqual(RunScreen.Battle, View.Screen, "전투가 끝났는데 화면이 남았다 · " + Where());
        }

        static IEnumerable<(string id, string box)> Foes(BattleScreenSnapshot snap)
        {
            for (int i = 0; i < snap.Enemies.Length; i++) if (snap.Enemies[i].Occupied) yield return (snap.Enemies[i].UnitId, "Enemy_" + (i + 1));
            if (snap.Boss != null) yield return (snap.Boss.UnitId, "Boss");
        }

        /// <summary>카드를 고르고, 남은 단계마다 고를 수 있는 첫 대상을 누르고, 확정한다. 끝내지 못하면 취소한다.</summary>
        IEnumerator PlayCard(int index)
        {
            var battle = Session.Battle;
            yield return Click("Card_" + (index + 1));
            for (int guard = 0; guard < 8 && Session.Battle == battle && BattleView != null; guard++)
            {
                var flow = Hold<CardInputFlow>("_flow");
                if (flow == null) yield break;
                var snap = battle.Capture();
                if (Hold<bool>("_modal"))
                {
                    var pick = UnityEngine.Object.FindObjectsByType<Button>(FindObjectsSortMode.None)
                        .Where(b => b.interactable && b.name.StartsWith("CardChoice_", StringComparison.Ordinal)).OrderByDescending(b => b.transform.position.y).FirstOrDefault();
                    if (pick == null) { yield return Click("Cancel"); yield break; }
                    yield return Click(pick.name);
                    continue;
                }
                if (flow.Ready) { yield return Click("ConfirmPick"); continue; }
                string target = flow.Options().Where(o => o.Valid).Select(o => Box(snap, o.Key)).FirstOrDefault(b => b != null);
                if (target == null) break;
                yield return Click(target);
            }
            if (Session.Battle == battle && BattleView != null && Hold<CardInputFlow>("_flow") != null) yield return Click("CancelPick");
        }

        static string Box(BattleScreenSnapshot snap, string key)
        {
            int ally = Array.FindIndex(snap.Allies, a => a.Occupied && a.UnitId == key), hand = Array.FindIndex(snap.Hand, c => c.InstanceId.ToString() == key);
            return ally >= 0 ? "Ally_" + (ally + 1) : hand >= 0 ? "Card_" + (hand + 1) : Foes(snap).Where(f => f.id == key).Select(f => f.box).FirstOrDefault();
        }

        // ===== 노드 =====

        /// <summary>화면 하나를 사람이 하는 순서로 넘긴다.</summary>
        IEnumerator Step()
        {
            Assert.IsNull(Session.Error, Where());
            foreach (var view in UnityEngine.Object.FindObjectsByType<MonoBehaviour>(FindObjectsSortMode.None))
                CollectionAssert.DoesNotContain(LegacyViews, view.GetType().Name, Where());
            CheckNoRetiredRules();
            if (View.Screen != RunScreen.Battle) CheckTexts();
            switch (View.Screen)
            {
                case RunScreen.Map:
                    CheckStarter(View.Run.RelicUses);
                    float until = Time.realtimeSinceStartup + 8f;
                    while (Find("FloorMove") != null && Time.realtimeSinceStartup < until) yield return null;
                    _nodes.Add(View.Run.Floor + "-" + View.Run.Node + " " + View.Run.NodeKind);
                    yield return Click("Node_" + View.Run.Node);
                    break;
                case RunScreen.Battle: yield return PlayBattle(); break;
                case RunScreen.Reward:
                    int? pick = RewardPick(View.Reward?.CardChoices ?? View.SpecialCards, View.Reward?.CanSkipCard ?? true);
                    yield return Click(pick.HasValue ? "RewardCard_" + (pick.Value + 1) : "RewardSkip");
                    yield return Click("RewardConfirm");
                    break;
                case RunScreen.Shop:
                    var slot = View.ShopSlots.Slots
                        .Where(s => s.CanBuy && (!FocusBoss || s.Kind != OfficialShopItemKind.Card || Preference(s.DefinitionId) + (s.Kind == OfficialShopItemKind.Card ? Wanted(s.DefinitionId) : 0) > 0))
                        .OrderByDescending(s => FocusBoss && s.Kind == OfficialShopItemKind.Relic ? 15 : Preference(s.DefinitionId) + (s.Kind == OfficialShopItemKind.Card ? Wanted(s.DefinitionId) : 0))
                        .FirstOrDefault();
                    if (slot != null)
                    {
                        yield return Click("ShopSlot_" + (slot.Slot + 1));
                        yield return Click("ShopBuy");
                        Assert.AreEqual(ShopSlotState.Sold, View.ShopSlots.Slots.First(s => s.OfferId == slot.OfferId).State, Where());
                    }
                    yield return Click("ShopLeave");
                    if (Named("ConfirmAccept") != null) yield return Click("ConfirmAccept");
                    break;
                case RunScreen.Rest:
                    if (View.NodeEffectConfirmed) { yield return Click("NodeContinue"); break; }
                    if (CanPress("Rest_1")) yield return Click("Rest_1");
                    else
                    {
                        yield return Click("Rest_2");
                        yield return Click("RestConfirm");
                        yield return Click("Rest_1");
                    }
                    yield return Click("RestConfirm");
                    break;
                case RunScreen.Event:
                    if (View.NodeEffectConfirmed) { yield return Click("NodeContinue"); break; }
                    var scene = View.EventScreen;
                    if (scene.Step == RunEventStep.Cards) yield return Click("EventCard_1");
                    else if (scene.Step == RunEventStep.WagerPrize) yield return Click("EventPrize_1");
                    else yield return Click("EventOption_" + scene.Options.First(o => o.Enabled && !o.Lethal && !o.NeedsRemoval).Option);
                    yield return Click("EventConfirm");
                    break;
                default: Assert.Fail("진행할 수 없는 화면 " + Where()); break;
            }
        }

        static string Print(RunMetaProgressDTO m) => string.Join("|", typeof(RunMetaProgressDTO).GetFields().OrderBy(f => f.Name, StringComparer.Ordinal)
            .Select(f => f.Name + "=" + (f.GetValue(m) is System.Collections.IEnumerable list && !(f.GetValue(m) is string) ? string.Join(",", list.Cast<object>()) : f.GetValue(m))));
        static readonly string Untouched = Print(new RunMetaProgressDTO());
        int _ruleChecks;

        /// <summary>폐기된 규칙(융합 충전, 무료 융합, 옛 메타 누적)이 런과 전투에 한 번도 쌓이지 않았다. 모든 화면 단계와 결과 직전에 본다.</summary>
        void CheckNoRetiredRules()
        {
            var held = (OfficialRunCheckpointSession)typeof(RunScreenSession).GetField("_run", Hidden).GetValue(Session);
            if (held?.Run == null) return;
            _ruleChecks++;
            Assert.NotNull(held.Run.OfficialCatalog, "공식 카탈로그 런 · " + Where());
            Assert.AreEqual((0, false, Untouched), (held.Run.FusionCharge, held.Run.FreeFusionPending, Print(held.Run.MetaProgress)), "폐기된 규칙 · " + Where());
            var player = Session.Battle?.Context.Player;
            if (player != null) Assert.AreEqual((0, false), (player.FusionCharge, player.FreeFusionAvailable), "폐기된 규칙 · " + Where());
        }

        IEnumerator Begin(string classId)
        {
            _ruleChecks = 0;
            _nodes.Clear();
            _inputs.Clear();
            _battles = 0;
            _usedTopObservations = 0;
            _starter = classId switch
            {
                "NEC" => "RD17-S01", "ELE" => "RD17-S02", "BEA" => "RD17-S03", "HOL" => "RD17-S04",
                _ => throw new ArgumentOutOfRangeException(nameof(classId))
            };
            // E3 스모크용 재현 시드. 아무 입력 없이 패배하는 대조군은 기존 시드를 유지한다.
            FixSeed(_idle ? 390 : classId switch { "NEC" => 394, "ELE" => 399, "BEA" => 392, "HOL" => 410,
                _ => throw new ArgumentOutOfRangeException(nameof(classId)) });
            yield return Click("NewRun");
            yield return Click("Class_" + classId);
            yield return Click("StartRun");
            CollectionAssert.AreEqual(new[] { _starter }, View.Run.Relics);
            CheckStarter(View.Run.RelicUses);
            Assert.AreEqual((RunScreen.Map, 1, 1), (View.Screen, View.Run.Floor, View.Run.Node));
        }

        IEnumerator PlayUntilResult(bool resumeEachFloor)
        {
            int floor = 1;
            for (int guard = 0; guard < 400 && View.Screen != RunScreen.Result; guard++)
            {
                yield return Step();
                if (!resumeEachFloor || View.Screen != RunScreen.Map || View.Run.Floor == floor) continue;
                // 층이 바뀔 때마다 게임을 껐다 켜고 이어 한다.
                floor = View.Run.Floor;
                var before = (floor, View.Run.Node, View.Run.Hp, View.Run.Gold, View.Run.Deck.Count);
                Close();
                yield return Launch();
                yield return Click("ContinueRun");
                Assert.AreEqual(before, (View.Run.Floor, View.Run.Node, View.Run.Hp, View.Run.Gold, View.Run.Deck.Count));
            }
            Debug.Log("[IMP-109] " + _starter + " 사용 완료 TOP 관찰 횟수 " + _usedTopObservations);
            Debug.Log("[W08] " + (View.Receipt == null ? "" : View.Receipt.Snapshot.ClassId + " " + View.Receipt.Snapshot.Outcome + " ") + View.Screen + " 노드 " + _nodes.Count + " 전투 " + _battles + " 폐기 규칙 확인 " + _ruleChecks + " 입력 " + string.Join(", ", _inputs.Select(p => p.Key + " " + p.Value)) + "\n[W08] " + string.Join(" / ", _nodes));
            Assert.AreEqual(RunScreen.Result, View.Screen, Where());
            CheckTexts();
        }

        /// <summary>
        /// 새 프로필에서 네 클래스로 45노드를 차례로 이긴다. 다음 클래스는 앞 런의 실제 승리 정산이 연다.
        /// 전투 상태·저장·해금을 바꾸지 않으며, 층이 바뀔 때마다 게임을 껐다 켜고 이어 한다.
        /// </summary>
        [UnityTest, Timeout(1500000)]
        public IEnumerator FourRuns_45NodesEach_ByScreenInputOnly()
        {
            foreach (string classId in new[] { "NEC", "ELE", "BEA", "HOL" })
            {
                yield return Begin(classId);
                yield return PlayUntilResult(true);
                CollectionAssert.AreEqual(Enumerable.Range(1, 5).SelectMany(f => Enumerable.Range(1, 9).Select(n => f + "-" + n)), _nodes.Select(n => n.Split(' ')[0]));
                var run = View.Receipt.Snapshot;
                Assert.AreEqual((classId, RunOutcome.Victory, 45, 5), (run.ClassId, run.Outcome, run.CompletedNodeCount, run.BossKills.Count));
                yield return BackToTitle();
            }
            Assert.AreEqual(4, View.Title.Profile.VictoryCount);
        }

        /// <summary>싸우지 않으면 져서 결과와 정산으로 끝나고 새 런을 시작할 수 있다.</summary>
        [UnityTest, Timeout(300000)]
        public IEnumerator IdleRun_IsDefeated_AndSettled()
        {
            _idle = true;
            yield return Begin("NEC");
            yield return PlayUntilResult(false);
            Assert.AreEqual(RunOutcome.Defeat, View.Receipt.Snapshot.Outcome);
            yield return BackToTitle();
            Assert.AreEqual(1, View.Title.Profile.DefeatCount);
        }

        IEnumerator BackToTitle()
        {
            yield return Click("ResultToTitle");
            Assert.AreEqual(RunScreen.Title, View.Screen);
            Assert.IsFalse(View.Title.CanContinue, "끝난 런은 이어 할 수 없다");
            Assert.IsTrue(CanPress("NewRun"));
        }

        /// <summary>같은 입력이면 같은 런이 되게 새 런의 시드를 고정한다. 규칙은 그대로다.</summary>
        void FixSeed(long seed) => typeof(RunScreenSession).GetField("_newSeed", Hidden).SetValue(Session, (Func<long>)(() => seed));
    }
}
