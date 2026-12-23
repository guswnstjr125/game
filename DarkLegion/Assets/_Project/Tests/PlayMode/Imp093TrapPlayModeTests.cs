using System.Collections;
using System.Linq;
using DarkLegion.Core;
using NUnit.Framework;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.TestTools;

namespace DarkLegion.Tests.PlayMode
{
    /// <summary>IMP-093 (#389) 함정 카드 설치와 발동을 실제 화면 자리로 확인한다 (DC-UI-BTL-10).</summary>
    [Category("IMP_093")]
    public sealed class Imp093TrapPlayModeTests : OfficialBattlePlayModeBase
    {
        const string Thorn = "RD15_C_COM_TR01";
        static readonly string[] All = Enumerable.Range(1, 4).Select(i => "RD15_C_COM_TR0" + i).Concat(Enumerable.Range(1, 6).Select(i => "RD15_C_BEA_TR0" + i)).ToArray();

        string Card(RuntimeCard card) => "Card_" + (System.Array.FindIndex(Snap.Hand, c => c.InstanceId == card.InstanceId) + 1);

        /// <summary>카드를 고르고 필요하면 확정한다.</summary>
        IEnumerator Play(RuntimeCard card)
        {
            yield return null; // 방금 넣은 카드가 손패에 놓일 때까지
            yield return Click(Card(card));
            if (Snap.Hand.Any(c => c.InstanceId == card.InstanceId)) yield return Click(Card(card));
            Assert.IsFalse(Snap.Hand.Any(c => c.InstanceId == card.InstanceId), "카드를 쓰지 못했다");
        }

        [UnityTest]
        public IEnumerator Install_FillsSlotsInOrder_AndTheFourthIsRefusedWithAReason()
        {
            yield return Open("ENC.F1.N1", "BEA");
            for (int i = 1; i <= 3; i++) StringAssert.Contains("빈 칸", TextOf("Trap_" + i));
            for (int i = 0; i < 3; i++)
            {
                var card = Give(All[i], 9100 + i);
                yield return null;
                StringAssert.Contains("스킬 · 함정", TextOf(Card(card)));
                yield return Play(card);
                StringAssert.StartsWith((i + 1) + "  ", TextOf("Trap_" + (i + 1)));
            }
            StringAssert.Contains("가시 덫", TextOf("Trap_1"));
            StringAssert.Contains("적 직접 공격 시", TextOf("Trap_1"));
            StringAssert.Contains("피해 5", TextOf("Trap_1"));
            StringAssert.Contains("피해 3 · 취약 1", TextOf("Trap_3"));
            AssertTextFits();

            var fourth = Give(Thorn, 9200);
            yield return null;
            StringAssert.Contains("함정은 3개까지 설치", TextOf(Card(fourth)));
            int crystal = Ctx.Player.CurrentCrystal;
            yield return Click(Card(fourth));
            Assert.AreEqual((3, crystal), (Ctx.Traps.Installed.Count, Ctx.Player.CurrentCrystal));
        }

        [UnityTest]
        public IEnumerator EveryTrap_FitsItsSlot_AndOpensItsDetail()
        {
            for (int start = 0; start < All.Length; start += 3)
            {
                yield return Open("ENC.F1.N1", "BEA");
                var ids = All.Skip(start).Take(3).ToArray();
                for (int i = 0; i < ids.Length; i++) Assert.IsTrue(Session.TryPlay(Session.BeginCard(Give(ids[i], 9100 + i).InstanceId)), ids[i]);
                Redraw();
                yield return null;
                AssertTextFits();
                yield return Click("Trap_1", PointerEventData.InputButton.Right);
                var text = Field<TMP_Text>("_modalText").text;
                StringAssert.Contains("설치한 순서대로 발동", text);
                StringAssert.DoesNotContain("[MISSING", text);
            }
        }

        [UnityTest]
        public IEnumerator Intent_MarksTheTrapsThatWillFire_ThenTheyFireAndLeaveTheirSlots()
        {
            yield return Open("ENC.F1.N1", "BEA");
            yield return Play(Give("RD15_C_COM_TR04", 9100));
            yield return Play(Give(Thorn, 9101));
            int enemy = System.Array.FindIndex(Snap.Enemies, e => e.Occupied && e.IntentInfo.Action == IntentAction.Attack) + 1;
            Assert.Greater(enemy, 0);
            StringAssert.Contains("발동 함정 2", TextOf("Enemy_" + enemy));
            AssertTextFits();
            Assert.IsFalse(Exists("TrapTarget"));
            ExecuteEvents.ExecuteHierarchy(Rect("Intent_" + enemy).gameObject, new PointerEventData(EventSystem.current), ExecuteEvents.pointerEnterHandler);
            Assert.Less(Vector2.Distance(At(Rect("TrapTarget")), At(Rect("Trap_2"))), 2f, "발동할 함정 칸을 두른다");
            yield return Click("Enemy_" + enemy, PointerEventData.InputButton.Right);
            StringAssert.Contains("발동할 함정: 2번", Field<TMP_Text>("_modalText").text);
            _view.GetType().GetMethod("CloseModal", Hidden).Invoke(_view, null);
            yield return Click("EndTurn");
            Assert.IsFalse(Ctx.Traps.Installed.Any(t => t.Card.CardId == Thorn));
            Assert.IsTrue(Ctx.Player.Deck.DiscardPile.Concat(Ctx.Player.Deck.DrawPile).Concat(Ctx.Player.Deck.Hand).Any(c => c.InstanceId == 9101), "발동한 카드는 버린 더미로 간다");
        }
    }
}
