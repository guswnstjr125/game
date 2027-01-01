using System.Collections;
using System.Collections.Generic;
using System.Linq;
using DarkLegion.Core;
using NUnit.Framework;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace DarkLegion.Tests.PlayMode
{
    /// <summary>IMP-099 EXEC-04 F01: 예고 조건이 여럿이어도 기본 화면에서 모두 보인다 (RD-20 §9.1). 기대 문구는 계약의 글자 그대로다.</summary>
    [Category("IMP_099")]
    public sealed class Imp099Exec04IntentPlayModeTests : OfficialBattlePlayModeBase
    {
        const string Blocked = "차단 예정", Retarget = "대상 변경 예정", Trap = "발동 함정 1", CanChange = "변경 가능";

        RuntimeMonster _ally, _taunter;

        RuntimeMonster Summon(string cardId, SlotPosition at, int id)
        {
            Assert.AreEqual(PlayResult.Ok, CardPlayer.Play(Ctx, new CardPlay { Card = Give(cardId, id), Position = at }), cardId);
            return Ctx.Allies.Last();
        }

        void Protect() { foreach (var unit in Ctx.Allies.Cast<RuntimeUnit>().Append(Ctx.Player).ToArray()) unit.Statuses.Apply(StatusType.Shield, 99, Ctx); }

        /// <summary>첫 아군을 노리는 공격 예고까지 진행한다.</summary>
        IEnumerator Aimed(string encounter = "ENC.F1.N1")
        {
            yield return Open(encounter);
            _ally = Summon("RD15_C_NEC_NM01", SlotPosition.Front, 9001);
            Protect();
            Assert.IsTrue(Session.TryEndTurn());
            Protect();
            Redraw();
            Assert.AreEqual((IntentAction.Attack, _ally.UnitId, false, false), State(Snap.Enemies[0]), "전제: 아군을 노리는 공격");
        }

        static (IntentAction, string, bool, bool) State(SlotView slot) => (slot.IntentInfo.Action, slot.IntentInfo.TargetUnitId, slot.IntentInfo.WillRetarget, slot.IntentInfo.Blocked);

        /// <summary>살아 있는 다른 아군의 도발로 예고 대상이 무효가 된다.</summary>
        void Taunt()
        {
            _taunter = Summon("RD15_C_NEC_NM03", SlotPosition.Middle, 9002);
            _taunter.Statuses.Apply(StatusType.Taunt, 1, Ctx);
            Redraw();
            Assert.IsFalse(_ally.IsDead, "전제: 대상은 살아 있다");
        }

        void Bind() { Ctx.Enemies[0].Statuses.Apply(StatusType.Bind, 1, Ctx); Redraw(); }

        void Install() { Assert.AreEqual(PlayResult.Ok, CardPlayer.Play(Ctx, new CardPlay { Card = Give("RD15_C_COM_TR01", 9100) })); Redraw(); }

        /// <summary>올리거나 누르지 않고 보이는 글: 적 칸과 그 예고.</summary>
        static void Shows(string[] wanted, string[] absent, string slot = "Enemy_1", string intent = "Intent_1")
        {
            var labels = new[] { slot, intent }.SelectMany(n => Rect(n).GetComponentsInChildren<TMP_Text>()).Distinct().ToArray();
            string text = string.Join("\n", labels.Select(l => l.text));
            foreach (string part in wanted) Assert.AreEqual(1, labels.Count(l => l.text.Contains(part)), "한 번 보여야 한다: " + part + "\n" + text);
            foreach (string part in absent) StringAssert.DoesNotContain(part, text);
            foreach (var label in labels)
            {
                label.ForceMeshUpdate();
                Assert.IsFalse(wanted.Any(label.text.Contains) && label.isTextTruncated, "줄임표: " + label.text);
            }
        }

        static void Hover(string box) => ExecuteEvents.Execute(Rect(box).gameObject, new PointerEventData(EventSystem.current), ExecuteEvents.pointerEnterHandler);

        [UnityTest]
        public IEnumerator ValidTarget_ShowsNeitherCondition_AndLinksTheTarget()
        {
            yield return Aimed();
            Shows(new[] { "→ " + CardName(_ally) }, new[] { Blocked, Retarget });
            Hover("Enemy_1");
            Assert.AreEqual(Rect("Ally_1").position, Rect("LinkTarget").position);
            Assert.IsTrue(Exists("Link"));
        }

        static string CardName(RuntimeMonster unit) => unit.DataId.EndsWith("NM01") ? "뼈 병사" : "뼈 골렘";

        [UnityTest]
        public IEnumerator TauntInvalidatesALivingTarget_ShowsRetargetOnly()
        {
            yield return Aimed();
            Taunt();
            Assert.AreEqual((true, false), (Snap.Enemies[0].IntentInfo.WillRetarget, Snap.Enemies[0].IntentInfo.Blocked), "전제");
            Shows(new[] { Retarget }, new[] { Blocked, "→", CardName(_ally) });
            Hover("Enemy_1");
            Assert.IsFalse(Exists("Link") || Exists("LinkTarget"));
        }

        [UnityTest]
        public IEnumerator DeadTarget_ShowsRetargetOnly()
        {
            yield return Aimed();
            Ctx.ExecuteJudgment(new JudgmentInputRecord("Test"), c => c.Queue.EnqueueMain(new DamageAction { Source = c.Player, Target = _ally, BaseDamage = 999, IgnoreDefense = true, IgnoreShield = true }));
            Redraw();
            Assert.IsTrue(_ally.IsDead && Snap.Enemies[0].IntentInfo.WillRetarget, "전제");
            Shows(new[] { Retarget }, new[] { Blocked, "→" });
            Hover("Enemy_1");
            Assert.IsFalse(Exists("Link") || Exists("LinkTarget"));
        }

        [UnityTest]
        public IEnumerator BlockedOnly_KeepsTheTargetAndItsLink()
        {
            yield return Aimed();
            Bind();
            Assert.AreEqual((false, true), (Snap.Enemies[0].IntentInfo.WillRetarget, Snap.Enemies[0].IntentInfo.Blocked), "전제");
            Shows(new[] { Blocked, "→ " + CardName(_ally) }, new[] { Retarget });
            Hover("Intent_1");
            Assert.AreEqual(Rect("Ally_1").position, Rect("LinkTarget").position);
        }

        [UnityTest]
        public IEnumerator BlockedAndRetarget_AreBothVisible_WithNoStaleTarget()
        {
            yield return Aimed();
            Bind();
            Taunt();
            Assert.AreEqual((true, true), (Snap.Enemies[0].IntentInfo.WillRetarget, Snap.Enemies[0].IntentInfo.Blocked), "전제");
            Shows(new[] { Blocked, Retarget, "공격" }, new[] { "→", CardName(_ally) });
            Hover("Enemy_1");
            Assert.IsFalse(Exists("Link") || Exists("LinkTarget"));
            AssertTextFits();
        }

        [UnityTest]
        public IEnumerator AfterTheNewChoice_TheNewNameAndLinkAppear_AndTheOldOnesAreGone()
        {
            yield return Aimed();
            Bind();
            Taunt();
            Protect();
            Assert.IsTrue(Session.TryEndTurn());
            Ctx.Enemies[0].Statuses.Remove(StatusType.Bind);
            Redraw();
            Assert.AreEqual((IntentAction.Attack, _taunter.UnitId, false, false), State(Snap.Enemies[0]), "전제: 새 대상");
            Shows(new[] { "→ " + CardName(_taunter) }, new[] { Retarget, Blocked, CardName(_ally) });
            Hover("Enemy_1");
            Assert.AreEqual(Rect("Ally_2").position, Rect("LinkTarget").position);
            Assert.AreEqual(1, Object.FindObjectsByType<RectTransform>(FindObjectsSortMode.None).Count(r => r.name == "Link"));
        }

        [UnityTest]
        public IEnumerator TargetlessAction_ShowsNoTargetAndNoRetarget()
        {
            yield return Open("ENC.F1.B1");
            bool Targetless() => Snap.Boss.IntentInfo.Action == IntentAction.Summon || Snap.Boss.IntentInfo.Action == IntentAction.Buff;
            for (int turn = 0; turn < 8 && !Targetless(); turn++)
            {
                Protect();
                Assert.IsTrue(Session.TryEndTurn());
            }
            Assert.IsTrue(Targetless(), "전제: 대상 없는 행동");
            Redraw();
            Shows(new string[0], new[] { "→", Retarget, Blocked }, "Boss", "BossIntent");
        }

        [UnityTest]
        public IEnumerator TrapMark_StaysNextToRetarget()
        {
            yield return Aimed();
            Install();
            Taunt();
            var info = Snap.Enemies[0].IntentInfo;
            Assert.AreEqual((true, false, 1), (info.WillRetarget, info.Blocked, info.Traps.Length), "전제");
            Shows(new[] { Retarget, Trap }, new[] { Blocked, "→" });
            Hover("Enemy_1");
            Assert.AreEqual(Rect("Trap_1").position, Rect("TrapTarget").position);
            Assert.IsFalse(Exists("Link") || Exists("LinkTarget"));
            AssertTextFits();
        }

        [UnityTest]
        public IEnumerator Refreshing_LeavesNoTraceOfTheOldTarget()
        {
            yield return Aimed();
            Hover("Enemy_1");
            Assert.IsTrue(Exists("Link"), "전제");
            Taunt();
            Bind();
            for (int i = 0; i < 2; i++)
            {
                Redraw();
                Assert.IsFalse(Exists("Link") || Exists("LinkTarget"), "다시 그리면 옛 연결선이 없다");
                Shows(new[] { Blocked, Retarget }, new[] { "→", CardName(_ally) });
            }
            Ctx.Enemies[0].Statuses.Remove(StatusType.Bind);
            _taunter.Statuses.Remove(StatusType.Taunt);
            Redraw();
            Shows(new[] { "→ " + CardName(_ally) }, new[] { Blocked, Retarget });
        }

        [UnityTest]
        public IEnumerator Boss_ShowsBothConditionsToo()
        {
            yield return Open("ENC.F1.B1");
            _ally = Summon("RD15_C_NEC_NM01", SlotPosition.Front, 9001);
            for (int turn = 0; turn < 8 && !(Snap.Boss.IntentInfo.Action == IntentAction.Attack && Snap.Boss.IntentInfo.TargetUnitId == _ally.UnitId); turn++)
            {
                foreach (var minion in Ctx.Enemies.Where(e => !e.IsBoss).ToArray()) minion.Statuses.Apply(StatusType.Stun, 1, Ctx);
                Protect();
                Assert.IsTrue(Session.TryEndTurn());
                Assert.IsFalse(_ally.IsDead, "전제: 아군 생존");
            }
            Assert.AreEqual((IntentAction.Attack, _ally.UnitId), (Snap.Boss.IntentInfo.Action, Snap.Boss.IntentInfo.TargetUnitId), "전제: 보스가 아군을 노린다");
            Taunt();
            var boss = Ctx.Enemies.Single(e => e.UnitId == Snap.Boss.UnitId);
            boss.Statuses.Apply(StatusType.Bind, 1, Ctx);
            Redraw();
            Assert.AreEqual((true, true), (Snap.Boss.IntentInfo.WillRetarget, Snap.Boss.IntentInfo.Blocked), "전제");
            Shows(new[] { Blocked, Retarget }, new[] { "→", CardName(_ally) }, "Boss", "BossIntent");
            AssertTextFits();
        }

        /// <summary>능력치·예고 행동은 조건이 겹쳐도 그대로 보인다.</summary>
        [UnityTest]
        public IEnumerator CompoundConditions_KeepTheActionAndTheStats()
        {
            yield return Aimed();
            string stats = Rect("Enemy_1").GetComponentsInChildren<TMP_Text>().Single(t => t.name == "Stats").text;
            Bind();
            Taunt();
            StringAssert.Contains("◀ 공격", TextOf("Intent_1"));
            StringAssert.Contains(stats, TextOf("Enemy_1"));
            StringAssert.Contains("HP " + Snap.Enemies[0].Hp + "/" + Snap.Enemies[0].MaxHp, TextOf("Enemy_1"));
            StringAssert.DoesNotContain(CanChange, TextOf("Enemy_1"), "바뀌는 까닭이 이미 보인다");
        }
    }

    /// <summary>IMP-099 EXEC-04 F03·F05: 칸에 늘 보이는 상태 수와 +N, 상세의 상태·능력치 출처. 기대 문구는 글자 그대로다.</summary>
    [Category("IMP_099")]
    public sealed class Imp099Exec04StatusPlayModeTests : OfficialBattlePlayModeBase
    {
        static readonly StatusType[] Seven = { StatusType.Burn, StatusType.Poison, StatusType.Weak, StatusType.Vulnerable, StatusType.Taunt, StatusType.Bind, StatusType.Stun };

        readonly List<string> _problems = new List<string>();
        Imp099ScreenContract Must => new Imp099ScreenContract(Field<UiDisplayText>("Display"), Catalog);
        void Audit(string screen, Imp099Expect expect) => _problems.AddRange(Imp099ScreenAudit.Run(screen, expect));
        static void Point<T>(string box, ExecuteEvents.EventFunction<T> what) where T : IEventSystemHandler => ExecuteEvents.Execute(Rect(box).gameObject, new PointerEventData(EventSystem.current), what);

        /// <summary>칸에 짧게 보이는 글, 상세에 보이는 글.</summary>
        static (string Short, string Long) Words(RuntimeUnit unit, StatusType type)
        {
            int n = unit.Statuses.Stacks(type);
            switch (type)
            {
                case StatusType.Burn: return ("화상" + n, "화상 " + n + " (라운드마다 1 감소)");
                case StatusType.Poison: return ("중독" + n, "중독 " + n + " (줄지 않음)");
                case StatusType.Weak: return ("약화" + n, "약화 " + n + "라운드");
                case StatusType.Vulnerable: return ("취약" + n, "취약 " + n + "라운드");
                case StatusType.Taunt: return ("방어형도발", "방어형 도발 (전장에 있는 동안)");
                case StatusType.Bind: return ("속박" + n, "속박 " + n + "라운드");
                default: return ("기절" + n, "기절 " + n + "라운드");
            }
        }

        /// <summary>감사기를 거치지 않고 칸의 글을 직접 센다.</summary>
        static void Shows(string box, RuntimeUnit unit, StatusType[] on, string when)
        {
            var label = Rect(box).GetComponentsInChildren<TMP_Text>().Single(t => t.name == "Statuses");
            label.ForceMeshUpdate();
            var words = label.text.Replace("방어형 도발", "방어형도발").Split(new[] { ' ', '\n' }, System.StringSplitOptions.RemoveEmptyEntries);
            var wanted = on.Select(t => Words(unit, t).Short).ToArray();
            var shown = words.Where(w => !w.StartsWith("+")).ToArray();
            Assert.AreEqual(System.Math.Min(4, on.Length), shown.Length, when + " 보이는 수 [" + label.text + "]");
            CollectionAssert.IsSubsetOf(shown, wanted, when);
            CollectionAssert.AllItemsAreUnique(shown, when);
            CollectionAssert.AreEqual(on.Length > 4 ? new[] { "+" + (on.Length - 4) } : new string[0], words.Where(w => w.StartsWith("+")), when + " +N [" + label.text + "]");
            Assert.IsFalse(label.isTextTruncated, when);
        }

        static void Lists(string text, RuntimeUnit unit, StatusType[] on, string when)
        {
            foreach (var type in Seven)
            {
                string line = Words(unit, type).Long, name = line.Substring(0, 2);
                int lines = text.Split(new[] { '\n' }).SelectMany(l => l.Split(new[] { ", " }, System.StringSplitOptions.None)).Count(part => part == line);
                Assert.AreEqual(on.Contains(type) ? 1 : 0, lines, when + " 상세 [" + name + "]\n" + text);
            }
        }

        [UnityTest]
        public IEnumerator Statuses_ZeroToSeven_ShowFourAndTheExactRest([Values("Player", "Ally_1", "Enemy_1", "Boss")] string box)
        {
            yield return Open(box == "Boss" ? "ENC.F1.B1" : "ENC.F1.N3");
            Assert.AreEqual(PlayResult.Ok, CardPlayer.Play(Ctx, new CardPlay { Card = Give("RD15_C_NEC_NM01", 9001), Position = SlotPosition.Front }));
            var unit = box == "Player" ? Ctx.Player : box == "Ally_1" ? (RuntimeUnit)Ctx.Allies[0] : Ctx.Enemies.Single(e => e.UnitId == (box == "Boss" ? Snap.Boss : Snap.Enemies[0]).UnitId);
            foreach (int count in new[] { 0, 1, 4, 5, 6, 7, 4 })
            {
                foreach (var type in Seven) if (unit.Statuses.Stacks(type) > 0) unit.Statuses.Remove(type);
                var on = Seven.Take(count).ToArray();
                foreach (var type in on) unit.Statuses.Apply(type, 2 + System.Array.IndexOf(Seven, type), Ctx);
                CollectionAssert.AreEqual(on, Seven.Where(t => unit.Statuses.Stacks(t) > 0), "전제: 상태 " + count + "개");
                Redraw();
                yield return null;
                string when = box + " " + count + "개";
                Shows(box, unit, on, when);
                Audit(when, Must.Battle(Snap));
                if (box == "Player") continue;
                yield return Click(box, PointerEventData.InputButton.Right);
                Lists(Field<TMP_Text>("_modalText").text, unit, on, when);
                Audit(when + " 상세", Must.UnitDetail(box == "Boss" ? Snap.Boss : box == "Ally_1" ? Snap.Allies[0] : Snap.Enemies[0]));
                yield return Tap(UnityEngine.InputSystem.Key.Escape);
            }
            Assert.IsTrue(_problems.Count == 0, string.Join("\n", _problems));
        }

        /// <summary>라운드가 지나 수치·기간이 바뀌고 사라지면 칸과 상세가 함께 바뀐다.</summary>
        [UnityTest]
        public IEnumerator Statuses_FollowDurationAndRemoval()
        {
            yield return Open("ENC.F1.N3");
            var enemy = Ctx.Enemies[0];
            enemy.Statuses.Apply(StatusType.Shield, 99, Ctx);
            foreach (var type in new[] { StatusType.Burn, StatusType.Poison, StatusType.Weak, StatusType.Vulnerable, StatusType.Bind }) enemy.Statuses.Apply(type, type == StatusType.Weak ? 1 : 3, Ctx);
            Redraw();
            string before = string.Join(" ", Seven.Select(t => enemy.Statuses.Stacks(t)));
            for (int round = 0; round < 3; round++)
            {
                var on = Seven.Where(t => enemy.Statuses.Stacks(t) > 0).ToArray();
                Shows("Enemy_1", enemy, on, "라운드 " + round);
                yield return null;
                yield return Click("Enemy_1", PointerEventData.InputButton.Right);
                Lists(Field<TMP_Text>("_modalText").text, enemy, on, "라운드 " + round);
                yield return Tap(UnityEngine.InputSystem.Key.Escape);
                Ctx.Player.Statuses.Apply(StatusType.Shield, 99, Ctx);
                enemy.Statuses.Apply(StatusType.Shield, 99, Ctx);
                Assert.IsTrue(Session.TryEndTurn());
                Redraw();
                yield return null;
            }
            Assert.AreNotEqual(before, string.Join(" ", Seven.Select(t => enemy.Statuses.Stacks(t))), "전제: 상태가 바뀌었다");
            Assert.AreEqual(0, enemy.Statuses.Stacks(StatusType.Weak), "전제: 사라진 상태가 있다");
        }

        /// <summary>같은 +1이라도 출처가 다르면 따로 적는다. 서로 지워 기본값으로 돌아와도 내역은 남는다.</summary>
        [UnityTest]
        public IEnumerator StatSources_StaySeparate_AndAddUp()
        {
            yield return Open("ENC.F1.N3");
            Assert.AreEqual(PlayResult.Ok, CardPlayer.Play(Ctx, new CardPlay { Card = Give("RD15_C_NEC_NM01", 9001), Position = SlotPosition.Front }));
            var ally = Ctx.Allies[0];
            int atk = Ctx.Cards.Get("RD15_C_NEC_NM01").Atk;
            Assert.AreEqual(atk, Snap.Allies[0].Atk, "전제: 보정 없음");
            IEnumerator Line(string expected)
            {
                Redraw();
                yield return null;
                yield return Click("Ally_1", PointerEventData.InputButton.Right);
                string text = Field<TMP_Text>("_modalText").text;
                Assert.AreEqual(expected ?? "", string.Join("/", text.Split('\n').Where(l => l.StartsWith("ATK") && l.Contains("기본"))), text);
                Audit(expected ?? "보정 없음", Must.UnitDetail(Snap.Allies[0]));
                yield return Tap(UnityEngine.InputSystem.Key.Escape);
            }
            yield return Line(null);
            Ctx.ExecuteJudgment(new JudgmentInputRecord("Test"), c => c.TryModifyAttack(ally, 1));
            yield return Line($"ATK {atk + 1}↑ (기본 {atk}, 이번 전투 +1)");
            Assert.IsTrue(Ctx.TryApplyTimedAttackBuff(ally, "EFF.A", 1, 2));
            yield return Line($"ATK {atk + 2}↑ (기본 {atk}, 이번 전투 +1, 2라운드 효과 +1)");
            Ctx.ExecuteJudgment(new JudgmentInputRecord("Test"), c => c.TryModifyAttack(ally, -2));
            yield return Line($"ATK {atk} (기본 {atk}, 이번 전투 −1, 2라운드 효과 +1)");
            Ctx.ExecuteJudgment(new JudgmentInputRecord("Test"), c => c.TryModifyAttack(ally, -1));
            yield return Line($"ATK {atk - 1}↓ (기본 {atk}, 이번 전투 −2, 2라운드 효과 +1)");
            Assert.IsTrue(_problems.Count == 0, string.Join("\n", _problems));
        }

        /// <summary>네 칸이 다 차면 다섯째 몬스터 카드는 까닭을 보이고, 눌러도 아무것도 바뀌지 않는다 (RD-04 §5.2).</summary>
        [UnityTest]
        public IEnumerator FullField_RefusesAFifthMonster_WithTheReason_AndChangesNothing()
        {
            yield return Open("ENC.F1.N3");
            foreach (var card in Ctx.Player.Deck.Hand.ToArray()) Ctx.Player.Deck.DiscardFromHand(card);
            for (int i = 0; i < 4; i++) Assert.IsTrue(Session.TryPlay(Session.BeginCard(Give("RD15_C_NEC_NM01", 9001 + i).InstanceId)), "준비 " + i);
            Give("RD15_C_NEC_NM01", 9100);
            Ctx.Player.CurrentCrystal = 9;
            Redraw();
            yield return null;
            var before = Snap;
            Assert.AreEqual((4, 1), (before.Allies.Count(a => a.Occupied), before.Hand.Length), "전제");
            StringAssert.Contains("빈 칸 없음", TextOf("Card_1"));
            yield return Click("Card_1");
            yield return Tap(UnityEngine.InputSystem.Key.Enter);
            Assert.AreEqual((before.Crystal, before.Hand.Length, before.Turn), (Snap.Crystal, Snap.Hand.Length, Snap.Turn));
            CollectionAssert.AreEqual(before.Allies.Select(a => a.UnitId), Snap.Allies.Select(a => a.UnitId));
        }

        /// <summary>쓸 수 없는 저주는 까닭을 보이고, 눌러도 아무것도 바뀌지 않는다 (RD-15 §22).</summary>
        [UnityTest]
        public IEnumerator UnusableCurse_SaysSo_AndChangesNothing([Values("CUR_002", "CUR_004")] string curse)
        {
            yield return Open("ENC.F1.N3");
            foreach (var card in Ctx.Player.Deck.Hand.ToArray()) Ctx.Player.Deck.DiscardFromHand(card);
            Give(curse, 9001);
            Ctx.Player.CurrentCrystal = 9;
            Redraw();
            yield return null;
            var before = Snap;
            Assert.AreEqual(1, before.Hand.Length, "전제");
            int hp = Ctx.Player.CurrentHP;
            StringAssert.Contains("사용할 수 없는 저주", TextOf("Card_1"));
            yield return Click("Card_1");
            yield return Tap(UnityEngine.InputSystem.Key.Enter);
            Assert.AreEqual((before.Crystal, 1, before.Turn), (Snap.Crystal, Snap.Hand.Length, Snap.Turn));
            Assert.AreEqual(hp, Ctx.Player.CurrentHP);
        }
    }
}
