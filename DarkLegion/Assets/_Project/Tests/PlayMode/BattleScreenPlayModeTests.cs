using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;
using DarkLegion.Core;

namespace DarkLegion.Tests.PlayMode
{
    /// <summary>
    /// 1층 노드 1 전투 화면(#46, PR #105)의 Unity PlayMode 스모크. 화면은 Assembly-CSharp에 있어 리플렉션으로 만든다.
    /// 안내(D-32)를 켠 채 `37` §3 순서대로 클릭만으로 진행한다. 기대값은 `BattleScreenTests`에 손으로 계산한 값과 같다.
    /// 마우스 드래그·키보드·시각 배치는 batchmode에서 볼 수 없어 여기서 확인하지 않는다.
    /// </summary>
    public sealed class BattleScreenPlayModeTests
    {
        GameObject _root;
        Component _view;
        Type _clicker;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            var viewType = Type.GetType("DarkLegion.UI.BattleScreenView, Assembly-CSharp");
            Assert.NotNull(viewType, "BattleScreenView를 찾지 못했습니다");
            _clicker = viewType.Assembly.GetType("DarkLegion.UI.Clicker");
            Assert.NotNull(_clicker);
            _root = new GameObject("BattleScreen");
            _view = _root.AddComponent(viewType);
            yield return null;
            yield return null;
        }

        [TearDown]
        public void TearDown()
        {
            // 화면은 BattleCanvas와 EventSystem을 따로 만들므로 같이 지운다.
            foreach (var name in new[] { "BattleCanvas", "EventSystem" })
            {
                var go = GameObject.Find(name);
                if (go != null) UnityEngine.Object.DestroyImmediate(go);
            }
            if (_root != null) UnityEngine.Object.DestroyImmediate(_root);
        }

        T Field<T>(string name) => (T)_view.GetType().GetField(name, BindingFlags.NonPublic | BindingFlags.Instance).GetValue(_view);

        BattleScreenSession Session => Field<BattleScreenSession>("_session");
        BattleScreenSnapshot Snap => Session.Capture();

        static void Click(Component clicker)
        {
            var left = clicker.GetType().GetField("Left").GetValue(clicker) as Action;
            Assert.NotNull(left, "Left 동작이 없습니다");
            left();
        }

        Component ClickerOn(Transform t) => t.GetComponent(_clicker);

        IEnumerator ClickHand(string cardId)
        {
            var row = Field<RectTransform>("_handRow");
            int index = Array.FindIndex(Snap.Hand, c => c.CardId == cardId);
            Assert.GreaterOrEqual(index, 0, cardId + "가 손패에 없습니다");
            Click(ClickerOn(row.GetChild(index)));
            yield return null;
        }

        IEnumerator ClickAlly(SlotPosition position)
        {
            var row = Field<RectTransform>("_allyRow");
            int index = Array.FindIndex(Snap.Allies, s => s.Position == position);
            Click(ClickerOn(row.GetChild(index)));
            yield return null;
        }

        IEnumerator ClickButton(string label)
        {
            var button = UnityEngine.Object.FindObjectsByType<Button>(FindObjectsSortMode.None).FirstOrDefault(b => b.GetComponentInChildren<Text>().text == label);
            Assert.NotNull(button, label + " 버튼이 없습니다");
            button.onClick.Invoke();
            yield return null;
        }

        [UnityTest]
        public IEnumerator Start_ShowsFirstBattleFromCore()
        {
            Assert.NotNull(Session, Field<Text>("_top").text);
            var s = Snap;
            Assert.AreEqual(80, s.Hp);
            Assert.AreEqual(3, s.Crystal);
            Assert.AreEqual(5, s.Hand.Length);
            Assert.AreEqual(1, s.Turn);
            Assert.AreEqual(1, s.TutorialStep);
            Assert.AreEqual(5, Field<RectTransform>("_handRow").childCount);
            Assert.AreEqual(2, s.Enemies.Count(e => e.Occupied));
            Assert.IsTrue(s.Enemies.Where(e => e.Occupied).All(e => e.IntentLabel == "단일 공격"), "의도는 종류 글자만");
            yield break;
        }

        [UnityTest]
        public IEnumerator CurseDetail_UsesDesignNameAndEffect()
        {
            var curse = Session.Context.Cards.Get("CUR_001").CreateCard(999, false);
            Session.Context.Player.Deck.AddToHand(curse);
            var card = Snap.Hand.Single(c => c.InstanceId == 999);
            var detail = (string)_view.GetType().GetMethod("CardDetail", BindingFlags.NonPublic | BindingFlags.Instance)
                .Invoke(_view, new object[] { card });
            StringAssert.StartsWith("허무\n비용 1\n", detail);
            StringAssert.Contains("아무 효과 없음", detail);
            StringAssert.Contains("소멸", detail);
            StringAssert.DoesNotContain("CUR_001", detail);
            Assert.IsTrue(Session.Context.Cards.Get("CUR_001").Exhaust);
            yield break;
        }

        [UnityTest]
        public IEnumerator Tutorial_LocksEndTurnAndFusion()
        {
            yield return ClickButton("턴 종료");
            Assert.AreEqual(1, Snap.Turn, "안내 중에는 턴 종료가 잠깁니다");
            Assert.IsFalse(Snap.EndTurnEnabled);
            Assert.IsFalse(Snap.FusionEnabled);
            string other = Snap.Hand.First(c => c.CardId != Snap.HighlightCardId).CardId;
            int before = Snap.Hand.Length;
            yield return ClickHand(other);
            Assert.AreEqual(before, Snap.Hand.Length, "안내가 요구하지 않은 카드는 쓸 수 없습니다");
            Assert.AreEqual(3, Snap.Crystal);
        }

        [UnityTest]
        public IEnumerator FirstBattle_Guided_SummonSacrificeLegionCommandEndTurn()
        {
            // 1단계: 파편 소환 (비용 0)
            string shard = Snap.HighlightCardId;
            var slot = Snap.HighlightAllySlot ?? SlotPosition.Front;
            yield return ClickHand(shard);
            yield return ClickAlly(slot);
            Assert.AreEqual(3, Snap.Crystal);
            Assert.AreEqual(4, Snap.Hand.Length);
            Assert.IsTrue(Snap.Allies.Single(a => a.Position == slot).Occupied);
            Assert.AreEqual(2, Snap.TutorialStep);

            // 2단계: 영혼 추출 → 파편 희생 (Crystal 3 + 2 = 5)
            yield return ClickHand(Snap.HighlightCardId);
            yield return ClickAlly(slot);
            Assert.AreEqual(3, Snap.Crystal);
            yield return ClickAlly(slot);
            yield return ClickButton("희생");
            yield return ClickButton("확인");
            Assert.AreEqual(5, Snap.Crystal);
            Assert.AreEqual(3, Snap.TutorialStep);

            // 3단계: 뼈 병사와 구울 (각 비용 1, 나머지 Crystal 3)
            var empty = Snap.Allies.Where(a => !a.Occupied).Select(a => a.Position).ToArray();
            yield return ClickHand(Snap.HighlightCardId);
            yield return ClickAlly(empty[0]);
            yield return ClickHand(Snap.HighlightCardId2 ?? Snap.Hand.First(c => c.Type == CardType.Monster).CardId);
            yield return ClickAlly(empty[1]);
            Assert.AreEqual(3, Snap.Crystal);
            Assert.AreEqual(2, Snap.Allies.Count(a => a.Occupied));
            Assert.AreEqual(0, Snap.TutorialStep, "1턴의 안내 3단계가 끝나면 입력 잠금이 풀립니다");
            Assert.IsTrue(Snap.EndTurnEnabled);

            // 공격/방어 전환
            var ally = Snap.Allies.First(a => a.Occupied);
            var before = ally.Command;
            int allyIndex = Array.FindIndex(Snap.Allies, a => a.UnitId == ally.UnitId);
            var cmd = Field<RectTransform>("_allyRow").GetChild(allyIndex).GetComponentsInChildren(_clicker, true).Skip(1).First();
            Click(cmd);
            yield return null;
            Assert.AreNotEqual(before, Snap.Allies.First(a => a.UnitId == ally.UnitId).Command, "공격/방어가 바뀌어야 합니다");

            // 턴 종료: 적 턴을 지나 턴 2, 안내 4(의도)·5(공격/방어)는 팁이라 3초 뒤 닫힌다
            yield return ClickButton("턴 종료");
            Assert.AreEqual(2, Snap.Turn);
            Assert.AreEqual(BattleOutcome.None, Snap.Outcome);
            Assert.AreEqual(4, Snap.TutorialStep);
            yield return new WaitForSecondsRealtime(3.3f);
            Assert.AreEqual(5, Snap.TutorialStep);
            yield return new WaitForSecondsRealtime(3.3f);
            Assert.AreEqual(0, Snap.TutorialStep);
        }

        [UnityTest]
        public IEnumerator FIX072_01_StaleChoiceClicks_DoNotFallThroughToCardPlayOrAllyCommand()
        {
            // 실제 BattleScreenView Clicker 콜백을 사용해 오래된 선택 요청 ID 재제출 시
            // 일반 카드 사용·선택 또는 아군 명령·선택으로 폴스루하지 않고 비용·상태·RNG·JU·사건이 불변임을 검증한다.
            var loaded = GameDataLoader.Load(Field<GameData>("_data"));
            var session = BattleScreenSession.StartFirstNecBattle(loaded, 17L, tutorialEnabled: false);
            var ctx = session.Context;
            var sink = new RecordingBattleEventSink();
            ctx.EventSink = sink;
            ctx.Player.CurrentCrystal = 6;
            _view.GetType().GetField("_session", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(_view, session);
            var refresh = _view.GetType().GetMethod("Refresh", BindingFlags.NonPublic | BindingFlags.Instance);
            refresh.Invoke(_view, null);
            yield return null;

            // 1) Discard 2장 선택 요청(기회 포착): 요청 #1 화면의 Clicker 2개 캡처
            var opp = ctx.Cards.Get("NEU_ACT_001").CreateCard(950, upgraded: false);
            ctx.Player.Deck.AddToHand(opp);
            Assert.IsTrue(session.TryPlay(opp.InstanceId, null));
            refresh.Invoke(_view, null);
            yield return null;

            var snap1 = Snap;
            Assert.AreEqual(BattleChoiceMode.Discard, snap1.Choice);
            Assert.IsTrue(snap1.ChoiceRequestId.HasValue);
            var handRow = Field<RectTransform>("_handRow");
            var clicker0 = ClickerOn(handRow.GetChild(0));
            var clicker1 = ClickerOn(handRow.GetChild(1));
            var staleCardAction0 = clicker0.GetType().GetField("Left").GetValue(clicker0) as Action;
            var staleCardAction1 = clicker1.GetType().GetField("Left").GetValue(clicker1) as Action;
            Assert.NotNull(staleCardAction0);
            Assert.NotNull(staleCardAction1);

            // 첫 Discard 완료 → 다음 선택 요청(#2) 생성 또는 선택 종료
            staleCardAction0();
            yield return null;

            int crystalBefore = ctx.Player.CurrentCrystal;
            int handBefore = ctx.Player.Deck.Hand.Count;
            long rngBefore = ctx.Random.ConsumedCount;
            int juBefore = ctx.Events.NextJuSequence;
            int evBefore = ctx.Events.NextEventSequence;
            int batchBefore = sink.BatchCount;
            var stateBefore = ctx.State;

            // 이전 요청(#1)의 오래된 카드 클릭 재제출 → 거부 및 상태·비용·RNG·JU·사건 불변
            staleCardAction1();
            yield return null;

            Assert.AreEqual(crystalBefore, ctx.Player.CurrentCrystal);
            Assert.AreEqual(handBefore, ctx.Player.Deck.Hand.Count);
            Assert.AreEqual(rngBefore, ctx.Random.ConsumedCount);
            Assert.AreEqual(juBefore, ctx.Events.NextJuSequence);
            Assert.AreEqual(evBefore, ctx.Events.NextEventSequence);
            Assert.AreEqual(batchBefore, sink.BatchCount);
            Assert.AreEqual(stateBefore, ctx.State);
            Assert.AreEqual(-1, Field<int>("_selectedCard"));

            // 선택 완전 종료 후에도 이전 요청(#1) 클릭이 일반 카드 사용·선택으로 폴스루하지 않음
            while (Snap.Choice == BattleChoiceMode.Discard)
                Assert.IsTrue(session.TryDiscard(Snap.Hand[0].InstanceId, Snap.ChoiceRequestId));
            refresh.Invoke(_view, null);
            yield return null;
            Assert.AreEqual(BattleChoiceMode.None, Snap.Choice);

            crystalBefore = ctx.Player.CurrentCrystal;
            handBefore = ctx.Player.Deck.Hand.Count;
            rngBefore = ctx.Random.ConsumedCount;
            juBefore = ctx.Events.NextJuSequence;
            evBefore = ctx.Events.NextEventSequence;
            batchBefore = sink.BatchCount;

            staleCardAction1();
            yield return null;

            Assert.AreEqual(crystalBefore, ctx.Player.CurrentCrystal);
            Assert.AreEqual(handBefore, ctx.Player.Deck.Hand.Count);
            Assert.AreEqual(rngBefore, ctx.Random.ConsumedCount);
            Assert.AreEqual(juBefore, ctx.Events.NextJuSequence);
            Assert.AreEqual(evBefore, ctx.Events.NextEventSequence);
            Assert.AreEqual(batchBefore, sink.BatchCount);
            Assert.AreEqual(-1, Field<int>("_selectedCard"));

            // 2) Replace 선택 요청 시점의 Front 아군 Clicker 캡처 → 교체 완료 후 재호출 시 아군 명령/선택으로 폴스루 금지
            for (int i = 0; i < BattleField.AllySlotCount; i++)
            {
                ctx.Field.TrySummonAlly(MonsterFactory.Token(4, 2, 0), (SlotPosition)i, ctx);
                ctx.Queue.Process();
            }
            ctx.ExecuteJudgment(new JudgmentInputRecord("TokenReplace"), c =>
                Assert.AreEqual(SummonResult.WaitingReplace, c.Field.TrySummonAlly(MonsterFactory.Token(5, 3, 0), null, c)),
                JudgmentInputKind.Player);
            refresh.Invoke(_view, null);
            yield return null;

            Assert.AreEqual(BattleChoiceMode.Replace, Snap.Choice);
            Assert.IsTrue(Snap.ChoiceRequestId.HasValue);
            var allyRow = Field<RectTransform>("_allyRow");
            var allyClicker = ClickerOn(allyRow.GetChild(0));
            var staleAllyAction = allyClicker.GetType().GetField("Left").GetValue(allyClicker) as Action;
            Assert.NotNull(staleAllyAction);

            // 정상 교체 1회 완료
            staleAllyAction();
            yield return null;
            Assert.AreEqual(BattleChoiceMode.None, Snap.Choice);

            crystalBefore = ctx.Player.CurrentCrystal;
            rngBefore = ctx.Random.ConsumedCount;
            juBefore = ctx.Events.NextJuSequence;
            evBefore = ctx.Events.NextEventSequence;
            batchBefore = sink.BatchCount;
            string frontUnitId = Snap.Allies[0].UnitId;

            // 선택 종료 후 오래된 Replace 아군 클릭 재제출 → 거부 및 _selectedAlly·상태·비용·RNG·JU·사건 불변
            staleAllyAction();
            yield return null;

            Assert.AreEqual(crystalBefore, ctx.Player.CurrentCrystal);
            Assert.AreEqual(rngBefore, ctx.Random.ConsumedCount);
            Assert.AreEqual(juBefore, ctx.Events.NextJuSequence);
            Assert.AreEqual(evBefore, ctx.Events.NextEventSequence);
            Assert.AreEqual(batchBefore, sink.BatchCount);
            Assert.AreEqual(frontUnitId, Snap.Allies[0].UnitId);
            Assert.IsNull(Field<string>("_selectedAlly"));
        }
    }
}
