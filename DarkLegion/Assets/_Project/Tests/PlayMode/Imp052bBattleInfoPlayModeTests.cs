using System.Collections;
using System.Linq;
using System.Text.RegularExpressions;
using DarkLegion.Core;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.TestTools;

namespace DarkLegion.Tests.PlayMode
{
    /// <summary>IMP-052B (#238) 예고·보스 정보·대기 적 수가 실제 화면에 보인다 (RC-UI12·RC-UI13).</summary>
    [Category("IMP_052B")]
    public sealed class Imp052bBattleInfoPlayModeTests : OfficialBattlePlayModeBase
    {
        void Kill(params RuntimeEnemy[] enemies)
        {
            Ctx.ExecuteJudgment(new JudgmentInputRecord("Kill"), c => c.Queue.EnqueueMain(new DamageGroupAction(enemies.Select(e => new DamageGroupHit
                { Source = c.Player, Target = e, BaseDamage = 999, Multiplier = 1, IgnoreDefense = true, IgnoreShield = true, EventSource = BattleEventSource.Skill }))));
            Redraw();
        }

        [UnityTest]
        public IEnumerator Intent_ShowsKindDamageAndTarget()
        {
            yield return Open("ENC.F1.N1");
            var intent = Snap.Enemies[0].IntentInfo;
            StringAssert.Contains("공격 " + intent.Damage, TextOf("Intent_1"));
            StringAssert.Contains("플레이어", TextOf("Intent_1"));
            StringAssert.Contains("변경 가능", TextOf("Enemy_1"));
            StringAssert.Contains("예상 피해 " + Snap.IncomingDamage, TextOf("Player"));
            Ctx.Enemies[0].Statuses.Apply(StatusType.Bind, 1, Ctx);
            Redraw();
            StringAssert.Contains("차단 예정", TextOf("Enemy_1"));
            StringAssert.DoesNotContain("예상 피해", TextOf("Player"));
            yield return null;
            AssertTextFits();
        }

        [UnityTest]
        public IEnumerator Intent_ShowsNoDamageNumber_WhileTheTargetIsUndecided()
        {
            yield return Open("ENC.F1.N1");
            Ctx.Player.Statuses.Apply(StatusType.Shield, 99, Ctx);
            Assert.IsTrue(Session.TrySummon(Give("RD15_C_NEC_NM01").InstanceId, SlotPosition.Front));
            Assert.IsTrue(Session.TryEndTurn());
            Redraw();
            StringAssert.Contains("공격 " + Snap.Enemies[0].IntentInfo.Damage, TextOf("Intent_1"));
            Ctx.ExecuteJudgment(new JudgmentInputRecord("Kill"), c => c.Queue.EnqueueMain(new DamageGroupAction(new[] { new DamageGroupHit
                { Source = c.Player, Target = c.Allies[0], BaseDamage = 999, Multiplier = 1, IgnoreDefense = true, IgnoreShield = true, EventSource = BattleEventSource.Skill } })));
            Redraw();
            StringAssert.Contains("대상 변경 예정", TextOf("Enemy_1"));
            string text = TextOf("Intent_1");
            StringAssert.Contains("공격", text);
            StringAssert.DoesNotMatch("[0-9]", text);
            StringAssert.DoesNotContain("대상 없음", text);
            yield return Click("Enemy_1", PointerEventData.InputButton.Right);
            StringAssert.DoesNotContain("공격 0", Field<TMPro.TMP_Text>("_modalText").text);
        }

        [UnityTest]
        public IEnumerator EveryBattleKind_FitsItsText()
        {
            foreach (var id in new[] { "ENC.F1.E1", "ENC.F2.E1", "ENC.F3.E1", "ENC.F4.E1", "ENC.F5.E1", "ENC.F1.B1", "ENC.F2.B1", "ENC.F3.B1", "ENC.F4.B1", "ENC.F5.B1" })
            {
                yield return Open(id);
                Give("RD15_C_NEC_NM01");
                yield return null;
                AssertTextFits();
                Assert.AreEqual(!Snap.BossBattle, Exists("Reserve"), id);
                if (!Snap.BossBattle) continue;
                StringAssert.Contains("행동 1단계", TextOf("Boss"));
                StringAssert.Contains("소환 1/1", TextOf("Boss"));
                Ctx.Enemies.First(e => !e.IsBoss).Statuses.Apply(StatusType.Taunt, 1, Ctx);
                Redraw();
                yield return null;
                StringAssert.Contains("직접 공격 불가", TextOf("Boss"));
                AssertTextFits();
            }
        }

        [UnityTest]
        public IEnumerator Reserve_CountsDownWithEachReinforcement_ThenStays()
        {
            yield return Open("ENC.F2.N3");
            Assert.AreEqual("대기 적 2", TextOf("Reserve"));
            Kill(Ctx.Enemies[0]);
            yield return null;
            Assert.AreEqual("대기 적 1", TextOf("Reserve"));
            StringAssert.Contains("행동 없음", string.Join("\n", Enumerable.Range(1, 4).Where(i => Exists("Intent_" + i)).Select(i => TextOf("Intent_" + i))));
            Kill(Ctx.Enemies[0]);
            yield return null;
            Assert.AreEqual("대기 적 0\n모두 등장", TextOf("Reserve"));
            AssertTextFits();
        }

        [UnityTest]
        public IEnumerator Reserve_MissingValue_IsNotShownAsZero()
        {
            yield return Open("ENC.F1.N1");
            var draw = _view.GetType().GetMethod("DrawBoard", Hidden);
            var snap = Snap;
            snap.QueuedEnemyCount = null;
            LogAssert.Expect(LogType.Error, new Regex("대기 적 수"));
            draw.Invoke(_view, new object[] { snap, true });
            draw.Invoke(_view, new object[] { snap, true });
            yield return null;
            StringAssert.Contains("[MISSING]", TextOf("Reserve"));
            LogAssert.NoUnexpectedReceived();
        }

        [UnityTest]
        public IEnumerator Hover_LinksTheIntentToItsTarget_WithoutChangingTheBattle()
        {
            yield return Open("ENC.F1.N1");
            var rng = Ctx.Random.ConsumedCount;
            var data = new PointerEventData(EventSystem.current);
            ExecuteEvents.Execute(Rect("Enemy_1").gameObject, data, ExecuteEvents.pointerEnterHandler);
            Assert.IsTrue(Exists("Link"));
            Assert.AreEqual(Rect("Player").position.x, Rect("LinkTarget").position.x, 1f);
            ExecuteEvents.Execute(Rect("Enemy_1").gameObject, data, ExecuteEvents.pointerExitHandler);
            yield return null;
            Assert.IsFalse(Exists("Link"));
            Assert.AreEqual(rng, Ctx.Random.ConsumedCount);
        }

        [UnityTest]
        public IEnumerator BossDetail_ListsEveryCondition()
        {
            yield return Open("ENC.F5.B1");
            yield return Click("Boss", PointerEventData.InputButton.Right);
            string text = Field<TMPro.TMP_Text>("_modalText").text;
            foreach (var part in new[] { "페이즈 1/2", "HP 25 이하", "추가 소환 1/1", "광역 1/1", "예고:", "변경 가능" }) StringAssert.Contains(part, text);
        }

        [UnityTest]
        public IEnumerator RelicLine_ShowsTheStartingRelic()
        {
            yield return Open("ENC.F1.N1");
            foreach (var use in Snap.Relics) Assert.IsTrue(Exists("Relic_" + use.RelicId));
            Assert.IsNotEmpty(Snap.Relics);
        }
    }
}
