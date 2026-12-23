using System.Collections;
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
    /// <summary>IMP-053 (#239) 실제 화면 자리로 넣는 공격·카드·턴 종료 입력 (RC-UI14~16).</summary>
    [Category("IMP_053")]
    public sealed class Imp053BattleInputPlayModeTests : OfficialBattlePlayModeBase
    {
        const string Monster = "RD15_C_NEC_NM01", EnemySkill = "RD15_C_COM_SS01";

        /// <summary>아군을 놓고 한 라운드 뒤로 간다.</summary>
        IEnumerator OpenReady(string encounter = "ENC.F1.N3", int allies = 3)
        {
            yield return Open(encounter);
            for (int i = 0; i < allies; i++) Assert.IsTrue(Session.TryPlay(Session.BeginCard(Give(Monster, 9100 + i).InstanceId)));
            Assert.IsTrue(Session.TryEndTurn());
            Redraw();
            yield return null;
        }

        IEnumerator WaitForAutoAttack()
        {
            for (float end = Time.unscaledTime + 5f; Exists("StopAutoAttack") && Time.unscaledTime < end;) yield return null;
            Assert.IsFalse(Exists("StopAutoAttack"));
        }

        string Card(int id) => "Card_" + (System.Array.FindIndex(Snap.Hand, c => c.InstanceId == id) + 1);

        string Print() => string.Join("|", Ctx.Turn, Ctx.Random.ConsumedCount, Ctx.Player.CurrentCrystal, Ctx.Player.CurrentHP,
            string.Join(",", Ctx.Allies.Select(a => a.CurrentHP + ":" + a.RemainingAttacks)), string.Join(",", Ctx.Enemies.Select(e => e.CurrentHP + ":" + e.Shield)),
            string.Join(",", Ctx.Player.Deck.Hand.Select(c => c.InstanceId)), string.Join(",", Ctx.Player.Deck.DiscardPile.Select(c => c.InstanceId)));

        static Rect Area(RectTransform rect)
        {
            Vector2 low = At(rect, 0f, 0f), high = At(rect, 1f, 1f);
            return UnityEngine.Rect.MinMaxRect(low.x, low.y, high.x, high.y);
        }

        static IEnumerator Drag(string from, string to)
        {
            Vector2 start = At(Rect(from)), end = At(Rect(to));
            var source = ExecuteEvents.GetEventHandler<IDragHandler>(Rect(from).gameObject);
            var data = new PointerEventData(EventSystem.current) { button = PointerEventData.InputButton.Left, position = start, pressPosition = start, dragging = true };
            ExecuteEvents.Execute(source, data, ExecuteEvents.beginDragHandler);
            data.position = end;
            ExecuteEvents.Execute(source, data, ExecuteEvents.dragHandler);
            yield return null;
            ExecuteEvents.Execute(source, data, ExecuteEvents.endDragHandler);
            yield return null;
            yield return null;
        }

        static void Hover(string name) =>
            ExecuteEvents.ExecuteHierarchy(Rect(name).gameObject, new PointerEventData(EventSystem.current), ExecuteEvents.pointerEnterHandler);

        [UnityTest]
        public IEnumerator Attack_ClickAllyThenEnemy_ShowsTheExpectedResultFirst()
        {
            yield return OpenReady();
            Assert.IsFalse(Exists("Command"), "공격·방어를 미리 정하는 버튼이 없다");
            yield return Click("Ally_1");
            Assert.IsTrue(Exists("Target") && Exists("Arrow"));
            StringAssert.Contains("공격할 적을 고르세요", TextOf("GuideLine"));
            foreach (var mark in Object.FindObjectsByType<RectTransform>(FindObjectsSortMode.None).Where(t => t.name == "Arrow"))
                for (int i = 1; i <= Snap.Enemies.Count(e => e.Occupied); i++)
                    Assert.IsFalse(Area(mark).Overlaps(Area(Rect("Intent_" + i))) || Area(mark).Overlaps(Area(Rect("Enemy_" + i))), "화살표가 예고나 칸의 글자를 가리지 않는다");
            var ally = Ctx.Allies[0];
            var enemy = Ctx.Enemies[0];
            var preview = Session.PreviewAttack(ally.UnitId, enemy.UnitId);
            Hover("Enemy_1");
            StringAssert.Contains("피해 -" + preview.Damage, TextOf("AttackPreview"));
            StringAssert.Contains("반격 -" + preview.CounterDamage, TextOf("AttackPreview"));
            yield return null;
            AssertTextFits();
            int hp = enemy.CurrentHP;
            yield return Click("Enemy_1");
            Assert.AreEqual(hp - preview.Damage, enemy.CurrentHP);
            Assert.AreEqual(0, ally.RemainingAttacks);
            Assert.IsNull(Field<string>("_selectedAlly"));
            Assert.IsFalse(Exists("AttackPreview"));
        }

        [UnityTest]
        public IEnumerator Attack_TauntBlocksOthers_WithReason_AndEscChangesNothing()
        {
            yield return OpenReady();
            Ctx.Enemies[0].Statuses.Apply(StatusType.Taunt, 1, Ctx);
            Redraw();
            yield return null;
            string before = Print();
            yield return Click("Ally_1");
            StringAssert.Contains("도발하는 적이 먼저입니다", TextOf("NoTarget"));
            var strip = Rect("ReasonStrip");
            var stats = Object.FindObjectsByType<RectTransform>(FindObjectsSortMode.None)
                .Where(r => r.name == "Stats").OrderBy(r => Vector2.Distance(At(r), At(strip))).First();
            Assert.LessOrEqual(At(strip, 0.5f, 1f).y, At(stats, 0.5f, 0f).y + 1f, "사유가 칸의 수치를 가리지 않는다");
            yield return Click("Enemy_2");
            Assert.AreEqual(before, Print());
            StringAssert.Contains("도발하는 적이 먼저입니다", TextOf("GuideLine"));
            Assert.NotNull(Field<string>("_selectedAlly"), "잘못 고르면 선택이 남는다");
            AssertTextFits();
            yield return Tap(Key.Escape);
            Assert.IsNull(Field<string>("_selectedAlly"));
            Assert.AreEqual(before, Print());
        }

        [UnityTest]
        public IEnumerator Attack_ByDrag_AlsoReachesTheBossBody()
        {
            yield return OpenReady("ENC.F1.B1");
            var boss = Ctx.Field.Boss;
            int hp = boss.CurrentHP;
            yield return Drag("Ally_1", "Boss");
            Assert.AreEqual(hp, boss.CurrentHP, "도발하는 하수인이 있으면 본체를 직접 공격하지 못한다");
            Ctx.ExecuteJudgment(new JudgmentInputRecord("Kill"), c => c.Queue.EnqueueMain(new DamageGroupAction(c.Enemies.Where(e => !e.IsBoss).Select(e => new DamageGroupHit
                { Source = c.Player, Target = e, BaseDamage = 999, Multiplier = 1, IgnoreDefense = true, IgnoreShield = true, EventSource = BattleEventSource.Skill }))));
            Redraw();
            yield return null;
            hp = boss.CurrentHP;
            yield return Drag("Ally_1", "Boss");
            Assert.Less(boss.CurrentHP, hp);
            hp = Ctx.Enemies.Sum(e => e.CurrentHP);
            yield return Drag("Ally_1", "Boss");
            Assert.AreEqual(hp, Ctx.Enemies.Sum(e => e.CurrentHP), "공격을 다 쓴 아군은 공격하지 못한다");
            Assert.IsNull(Field<string>("_selectedAlly"));
            Assert.IsFalse(Exists("Target"));
        }

        [UnityTest]
        public IEnumerator AutoAttack_UsesEveryAttack_AndDoesNotEndTheTurn()
        {
            yield return OpenReady();
            StringAssert.Contains("남은 공격 3", TextOf("AutoAttack"));
            yield return Click("AutoAttack");
            Assert.IsTrue(Exists("StopAutoAttack"));
            yield return WaitForAutoAttack();
            Assert.AreEqual(0, Snap.AttacksLeft);
            Assert.AreEqual(2, Ctx.Turn);
            Assert.IsFalse(Rect("AutoAttack").GetComponent<Button>().interactable);
            StringAssert.Contains("공격할 아군 없음", TextOf("AutoAttack"));
            AssertTextFits();
        }

        [UnityTest]
        public IEnumerator AutoAttack_StopsAfterTheRunningAttack([Values(Key.A, Key.Escape)] Key key)
        {
            yield return OpenReady();
            yield return Tap(Key.A);
            Assert.AreEqual(2, Snap.AttacksLeft, "첫 공격은 바로 한다");
            yield return Tap(Key.Space);
            Assert.AreEqual(2, Ctx.Turn, "진행 중에는 턴을 끝낼 수 없다");
            yield return Tap(key);
            yield return new WaitForSecondsRealtime(0.6f);
            Assert.AreEqual(2, Snap.AttacksLeft);
            Assert.IsTrue(Exists("AutoAttack"));
            yield return Click("Ally_2");
            Assert.NotNull(Field<string>("_selectedAlly"), "멈춘 뒤에는 바로 조작할 수 있다");
        }

        /// <summary>FV-01의 화면 쪽: 버튼 한 번으로 한 자동 공격과, 같은 시드의 새 전투에서 클릭으로 한 개별 공격의 결과가 같다.</summary>
        [UnityTest]
        public IEnumerator AutoAttack_EqualsClickingTheSameAttacks([Values("ENC.F1.N3", "ENC.F1.E1", "ENC.F5.B1")] string encounter)
        {
            yield return OpenReady(encounter);
            var sink = new RecordingBattleEventSink();
            Ctx.EventSink = sink;
            var names = Ctx.Allies.Cast<RuntimeUnit>().Concat(Ctx.Enemies).ToDictionary(u => u.EntityId.Value, u => u.UnitId);
            yield return Click("AutoAttack");
            yield return WaitForAutoAttack();
            string expected = Print();
            var plan = sink.SnapshotBatches().SelectMany(b => b.Events)
                .Where(e => e.Kind == BattleEventKind.DamageApplied && e.Source == BattleEventSource.DirectAttack)
                .Select(e => (Ally: names[e.ActorEntityId.Value], Enemy: names[e.TargetEntityId.Value])).ToArray();
            Assert.IsNotEmpty(plan);

            yield return OpenReady(encounter);
            foreach (var (ally, enemy) in plan)
            {
                yield return Click("Ally_" + (1 + System.Array.FindIndex(Snap.Allies, a => a.UnitId == ally)));
                yield return Click(Snap.Boss?.UnitId == enemy ? "Boss" : "Enemy_" + (1 + System.Array.FindIndex(Snap.Enemies, e => e.UnitId == enemy)));
            }
            Assert.AreEqual(expected, Print());
            Assert.AreEqual(2, Ctx.Turn);
        }

        [UnityTest]
        public IEnumerator EndTurn_ShowsWhatIsLeft_AndMakesNoAttack()
        {
            yield return OpenReady();
            StringAssert.Contains("공격 3", TextOf("EndTurn"));
            Assert.AreEqual("턴 종료", Rect("EndTurn").GetComponentInChildren<TMP_Text>().text);
            var own = Ctx.Allies.Select(a => (BattleEntityId?)a.EntityId).ToArray();
            var sink = new RecordingBattleEventSink();
            Ctx.EventSink = sink;
            yield return Click("EndTurn");
            Assert.AreEqual(3, Ctx.Turn);
            Assert.IsFalse(sink.SnapshotBatches().SelectMany(b => b.Events).Any(e => e.Source == BattleEventSource.DirectAttack && own.Contains(e.ActorEntityId)));
        }

        [UnityTest]
        public IEnumerator Card_EnemyTarget_ByClickDragAndKeyboard()
        {
            yield return OpenReady();
            for (int i = 0; i < 3; i++) Give(EnemySkill, 9001 + i);
            yield return null;
            string before = Print();
            yield return Click(Card(9001));
            Assert.IsTrue(Exists("Target"));
            yield return Click("Ally_1");
            yield return Click("CancelPick");
            Assert.AreEqual(before, Print(), "취소하면 변화가 없다");

            yield return Click(Card(9001));
            int hp = Ctx.Enemies[0].CurrentHP;
            yield return Click("Enemy_1");
            Assert.AreEqual(8, Ctx.Player.CurrentCrystal);
            Assert.Less(Ctx.Enemies[0].CurrentHP, hp);

            yield return Drag(Card(9002), "Enemy_1");
            Assert.AreEqual(7, Ctx.Player.CurrentCrystal);

            yield return Click(Card(9003));
            yield return Tap(Key.Tab);
            Assert.IsTrue(Exists("Aim"));
            yield return Tap(Key.Enter);
            Assert.AreEqual(6, Ctx.Player.CurrentCrystal);
            Assert.AreEqual(-1, Field<int>("_selectedCard"));
        }

        [UnityTest]
        public IEnumerator Card_WithoutTarget_NeedsAConfirm()
        {
            yield return OpenReady();
            for (int i = 0; i < 3; i++) Give("RD15_C_G03", 9001 + i);
            yield return null;
            yield return Click(Card(9001));
            Assert.AreEqual(9, Ctx.Player.CurrentCrystal, "한 번 누르면 고르기만 한다");
            StringAssert.Contains("확정하면", TextOf("GuideLine"));
            yield return Click(Card(9001));
            int crystal = Ctx.Player.CurrentCrystal;
            Assert.Less(crystal, 9);
            yield return Click(Card(9002));
            yield return Tap(Key.Enter);
            Assert.Less(Ctx.Player.CurrentCrystal, crystal);
            crystal = Ctx.Player.CurrentCrystal;
            yield return Click(Card(9003));
            yield return Click("ConfirmPick");
            Assert.Less(Ctx.Player.CurrentCrystal, crystal);
        }

        [UnityTest]
        public IEnumerator Card_HandAndDiscardChoices()
        {
            yield return Open("ENC.F1.N3");
            Give("RD15_C_G22", 9001);
            Give(EnemySkill, 9002);
            yield return null;
            yield return Click(Card(9001));
            StringAssert.Contains("버릴 공통 스킬", TextOf("GuideLine"));
            yield return Click(Card(9002));
            Assert.IsTrue(Ctx.Player.Deck.DiscardPile.Any(c => c.InstanceId == 9002));
            Give("RD15_C_G23", 9003);
            yield return null;
            string before = Print();
            yield return Click(Card(9003));
            Assert.IsTrue(Exists("CardChoices"));
            yield return Click("Cancel");
            Assert.AreEqual(before, Print());
            Assert.AreEqual(-1, Field<int>("_selectedCard"));
            yield return Click(Card(9003));
            yield return Click("CardChoice_9002");
            Assert.IsTrue(Ctx.Player.Deck.Hand.Any(c => c.InstanceId == 9002));
        }

        [UnityTest]
        public IEnumerator Summon_ByDrag_GoesToTheMarkedLowestSlot()
        {
            yield return Open("ENC.F1.N3");
            Give(Monster, 9001);
            yield return null;
            yield return Drag(Card(9001), "Enemy_1");
            Assert.IsEmpty(Ctx.Allies, "적 위에 놓으면 소환하지 않는다");
            Assert.AreEqual(-1, Field<int>("_selectedCard"));
            yield return Drag(Card(9001), "Ally_3");
            Assert.IsTrue(Snap.Allies[0].Occupied, "번호가 가장 작은 빈 칸에 들어간다");
        }

        [UnityTest]
        public IEnumerator FullHand_IsReadable_WithZoomAndReasons()
        {
            yield return OpenReady();
            foreach (var card in Ctx.Player.Deck.Hand.ToArray()) Ctx.Player.Deck.DiscardFromHand(card);
            var ids = new[] { Monster, EnemySkill, "RD15_C_NEC_NM12", "RD15_C_NEC_TP03", "RD15_C_G22", "RD15_C_HOL_TP02", "RD15_C_NEC_SK08", "CUR_001", "RD15_C_ELE_SS01", "RD15_C_BEA_TP01" };
            for (int i = 0; i < ids.Length; i++) Give(ids[i], 9001 + i, 1);
            yield return null;
            AssertTextFits();
            Assert.AreEqual(10, Snap.Hand.Length);
            for (int i = 1; i <= 10; i++)
            {
                Hover("Card_" + i);
                Assert.IsTrue(Exists("HandZoom"));
                yield return null;
                AssertTextFits();
                Assert.AreSame(Rect("Card_" + i).gameObject, Hit(At(Rect("Card_" + i))), "확대가 클릭을 가로채지 않는다");
            }
            Assert.IsTrue(Snap.Hand.Any(c => c.BlockedReason == "크리스탈 부족"));
            StringAssert.Contains("크리스탈 부족", TextOf("Hand"));
        }
    }
}
