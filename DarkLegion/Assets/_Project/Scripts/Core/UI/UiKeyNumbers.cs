using System.Text.RegularExpressions;

namespace DarkLegion.Core
{
    /// <summary>
    /// 핵심 수치(HP·ATK·비용)를 28 이상으로 보이게 한다 (RD-20 §13). 한 줄에 다른 글과 함께 있어도 숫자만 키운다.
    /// 능력치 줄과 증감("HP +24")만 고른다. "HP 8 이상 필요", "비용 1 감소"처럼 문장 속의 수는 본문이다.
    /// </summary>
    public static class UiKeyNumbers
    {
        public const int MinimumSize = 28;

        static readonly Regex Pattern = new Regex(
            @"(?<=HP )(\d+/\d+|[+\-−]?\d+(?= +(ATK|·|\(최대)|\r?$))|(?<=ATK )[+\-−]?\d+(?=[↑↓]? *(· *)?(DEF|\r?$|\(기본))|(?<=(^|\] *|· |\()비용 )\d+",
            RegexOptions.Multiline | RegexOptions.CultureInvariant);

        /// <summary>표식 없이 글자 그대로 보이는 글.</summary>
        public static string Plain(string text) => string.IsNullOrEmpty(text) || text.IndexOf('<') < 0 ? text : "<noparse>" + Shield(text) + "</noparse>";

        /// <summary>글 속의 &lt;/noparse&gt;가 표식을 끝내지 못하게 꺾쇠 뒤에서 끊는다.</summary>
        static string Shield(string text) => Regex.Replace(text, "<(/noparse>)", "<</noparse><noparse>$1", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        /// <summary>TextMeshPro 표식을 단 글. 원래 글에 있던 꺾쇠는 그대로 글자로 보인다.</summary>
        public static string Mark(string text)
        {
            if (string.IsNullOrEmpty(text)) return text;
            string marked = Pattern.Replace(Shield(text), m => "</noparse><size=" + MinimumSize + ">" + m.Value + "</size><noparse>");
            return marked.Length == text.Length && text.IndexOf('<') < 0 ? text : "<noparse>" + marked + "</noparse>";
        }
    }
}
