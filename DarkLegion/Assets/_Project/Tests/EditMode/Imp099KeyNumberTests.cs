using System.Text.RegularExpressions;
using DarkLegion.Core;
using NUnit.Framework;

namespace DarkLegion.Tests.EditMode
{
    /// <summary>IMP-099 (#395): 핵심 수치만 골라 키운다 (RD-20 §13 RV-20-11).</summary>
    [Category("IMP_099")]
    public sealed class Imp099KeyNumberTests
    {
        [TestCase("HP 7/80", "HP {7/80}")]
        [TestCase("ATK 3 DEF 0", "ATK {3} DEF 0")]
        [TestCase("ATK 12", "ATK {12}")]
        [TestCase("ATK 12↑ DEF 5↓", "ATK {12}↑ DEF 5↓")]
        [TestCase("HP 5/8   ATK 6↑   DEF 0", "HP {5/8}   ATK {6}↑   DEF 0")]
        [TestCase("ATK 6↑ (기본 4, 이번 전투 +2)", "ATK {6}↑ (기본 4, 이번 전투 +2)")]
        [TestCase("[1]  비용 2 (-1)", "[1]  비용 {2} (-1)")]
        [TestCase("비용 3  몬스터", "비용 {3}  몬스터")]
        [TestCase("몬스터 · 비용 3\nHP 17  ATK 6  DEF 1\n\n전투당 2회.", "몬스터 · 비용 {3}\nHP {17}  ATK {6}  DEF 1\n\n전투당 2회.")]
        [TestCase("HP 80 · 크리스탈 3 · 골드 0", "HP {80} · 크리스탈 3 · 골드 0")]
        [TestCase("1번 · HP 10 · ATK 3 · DEF 1", "1번 · HP {10} · ATK {3} · DEF 1")]
        [TestCase("고를 수 없음: HP 8 이상 필요.", "고를 수 없음: HP 8 이상 필요.")]
        [TestCase("다음 카드의 비용 1 감소. 아군 ATK 2 증가, HP 3 회복.", "다음 카드의 비용 1 감소. 아군 ATK 2 증가, HP 3 회복.")]
        [TestCase("대상의 ATK +2. DEF 무시.", "대상의 ATK +2. DEF 무시.")]
        [TestCase("융합: 레시피를 고르세요. (비용 2)\n재료", "융합: 레시피를 고르세요. (비용 {2})\n재료")]
        [TestCase("해골 · 최대 HP 8 · 부활 HP 3", "해골 · 최대 HP {8} · 부활 HP {3}")]
        [TestCase("HP +24\n요청량 24 (최대 HP의 30%)", "HP {+24}\n요청량 24 (최대 HP의 30%)")]
        [TestCase("HP +16 (최대 16)", "HP {+16} (최대 16)")]
        [TestCase("최대 HP −8\nHP -10", "최대 HP {−8}\nHP {-10}")]
        [TestCase("ATK +1\nDEF +1", "ATK {+1}\nDEF +1")]
        [TestCase("다른 아군 전체의 HP +2, ATK +1과 보호막 2.", "다른 아군 전체의 HP +2, ATK +1과 보호막 2.")]
        [TestCase("", "")]
        [TestCase(null, null)]
        public void Mark_EnlargesOnlyTheStatNumbers(string text, string expected)
        {
            string marked = UiKeyNumbers.Mark(text);
            Assert.AreEqual(expected, marked == null ? null : Plain(marked).Replace("<size=28>", "{").Replace("</size>", "}"));
        }

        [Test]
        public void Mark_KeepsAngleBracketsAsText()
        {
            Assert.AreEqual("<noparse><저주이름> 추가</noparse>", UiKeyNumbers.Mark("<저주이름> 추가"));
            Assert.AreEqual("<noparse><</noparse><noparse>/noparse><size=99>HP </noparse><size=28>5</size><noparse></noparse>", UiKeyNumbers.Mark("</noparse><size=99>HP 5"), "원래 글이 표식을 끝내지 못한다");
            Assert.AreEqual("<noparse><</noparse><noparse>/NoParse>글</noparse>", UiKeyNumbers.Plain("</NoParse>글"));
            Assert.AreEqual("턴 3", UiKeyNumbers.Mark("턴 3"), "고칠 것이 없으면 그대로 둔다");
        }

        static string Plain(string marked) => Regex.Replace(marked, "</?noparse>", "");
    }
}
