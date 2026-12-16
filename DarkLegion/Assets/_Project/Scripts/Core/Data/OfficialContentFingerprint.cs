using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace DarkLegion.Core
{
    /// <summary>
    /// 공식 콘텐츠 판본 지문 (IMP-049A, `01` D-101·D-102, `RD-19` §10, `RD-18` §11).
    /// 검증을 통과한 16종 논리 테이블 전체 데이터를 구조적으로 정규화해 SHA-256으로 요약한다. 난수를 쓰지 않는다.
    /// <para>정규화 형식 `DLCF1` (충돌 없는 접두·길이 부호화):</para>
    /// <list type="bullet">
    /// <item>머리말 <c>DLCF1|</c>, 이어서 <see cref="SchemaTableNames.All"/> 순서로 테이블마다 <c>T</c> + 문자열(테이블 이름) + <c>N</c> + 행 수 + <c>;</c> + 행(객체)들.</item>
    /// <item>문자열 <c>s</c> + UTF-16 길이 + <c>:</c> + 원문. 객체 <c>o</c> + 필드 수 + <c>{</c> + (문자열 키 + 값)… + <c>}</c>, 키는 서수 정렬.</item>
    /// <item>배열 <c>a</c> + 개수 + <c>[</c> + 값… + <c>]</c>, 순서 보존. <c>null</c>은 <c>n</c>, 참·거짓은 <c>t</c>·<c>f</c>.</item>
    /// <item>숫자 <c>d</c> + 값 + <c>;</c>. 정수 값은 문화권 독립 정수 표기, 그 밖의 실수는 문화권 독립 왕복(R) 표기.</item>
    /// <item>정규화 문자열의 UTF-8 바이트를 SHA-256으로 요약해 소문자 16진수 64자리로 쓴다.</item>
    /// </list>
    /// 파일 경로·수정 시각·Git SHA·JSON 바깥 공백·들여쓰기·줄바꿈·객체 필드 순서는 정규화 전에 사라지므로 지문에 영향이 없다.
    /// 행 순서·배열 순서·자료형·문자열 값은 지문에 들어간다.
    /// </summary>
    public static class OfficialContentFingerprint
    {
        public const string FormatId = "DLCF1";
        public const int HexLength = 64;

        /// <summary>검증된 공식 카탈로그 16종 테이블의 지문.</summary>
        public static string Compute(ValidatedSchemaCatalog schema)
        {
            if (schema == null) throw new ArgumentNullException(nameof(schema));
            return Hash(Canonicalize(SchemaTableNames.All, schema.RowsOf));
        }

        /// <summary>소문자 16진수 64자리인지 (형식만 검사한다).</summary>
        public static bool IsWellFormed(string fingerprint)
        {
            if (fingerprint == null || fingerprint.Length != HexLength) return false;
            foreach (char c in fingerprint)
                if (!((c >= '0' && c <= '9') || (c >= 'a' && c <= 'f'))) return false;
            return true;
        }

        /// <summary>정규화 문자열 (`DLCF1`). 테이블 순서는 <paramref name="tables"/> 순서다.</summary>
        internal static string Canonicalize(IReadOnlyList<string> tables, Func<string, IReadOnlyList<DataRow>> rowsOf)
        {
            if (tables == null) throw new ArgumentNullException(nameof(tables));
            if (rowsOf == null) throw new ArgumentNullException(nameof(rowsOf));
            var sb = new StringBuilder(1 << 16);
            sb.Append(FormatId).Append('|');
            foreach (string table in tables)
            {
                var rows = rowsOf(table) ?? throw new InvalidOperationException("table rows are required: " + table);
                sb.Append('T');
                AppendString(sb, table);
                sb.Append('N').Append(rows.Count.ToString(CultureInfo.InvariantCulture)).Append(';');
                foreach (var row in rows)
                {
                    if (row == null) throw new InvalidOperationException("null row in table " + table);
                    var columns = row.Columns.OrderBy(c => c, StringComparer.Ordinal).ToList();
                    sb.Append('o').Append(columns.Count.ToString(CultureInfo.InvariantCulture)).Append('{');
                    foreach (string column in columns)
                    {
                        row.TryGetRaw(column, out object value);
                        AppendString(sb, column);
                        AppendValue(sb, value);
                    }
                    sb.Append('}');
                }
            }
            return sb.ToString();
        }

        internal static string Hash(string canonical)
        {
            byte[] digest;
            using (var sha = SHA256.Create())
                digest = sha.ComputeHash(Encoding.UTF8.GetBytes(canonical));
            var hex = new StringBuilder(HexLength);
            foreach (byte b in digest) hex.Append(b.ToString("x2", CultureInfo.InvariantCulture));
            return hex.ToString();
        }

        private static void AppendString(StringBuilder sb, string value)
        {
            sb.Append('s').Append(value.Length.ToString(CultureInfo.InvariantCulture)).Append(':').Append(value);
        }

        private static void AppendValue(StringBuilder sb, object value)
        {
            switch (value)
            {
                case null:
                    sb.Append('n');
                    return;
                case bool b:
                    sb.Append(b ? 't' : 'f');
                    return;
                case string s:
                    AppendString(sb, s);
                    return;
                case int i:
                    AppendNumber(sb, i);
                    return;
                case long l:
                    sb.Append('d').Append(l.ToString(CultureInfo.InvariantCulture)).Append(';');
                    return;
                case double d:
                    AppendNumber(sb, d);
                    return;
                case IReadOnlyDictionary<string, object> roDict:
                    AppendObject(sb, roDict.Keys, k => roDict[k]);
                    return;
                case IDictionary<string, object> dict:
                    AppendObject(sb, dict.Keys, k => dict[k]);
                    return;
                case IReadOnlyList<object> roList:
                    AppendArray(sb, roList.Count, i => roList[i]);
                    return;
                case IList<object> list:
                    AppendArray(sb, list.Count, i => list[i]);
                    return;
                default:
                    throw new InvalidOperationException("unsupported catalog value type " + value.GetType().FullName);
            }
        }

        private static void AppendNumber(StringBuilder sb, double d)
        {
            if (double.IsNaN(d) || double.IsInfinity(d)) throw new InvalidOperationException("non-finite catalog number");
            sb.Append('d');
            if (Math.Floor(d) == d && d >= -9223372036854775808.0 && d < 9223372036854775808.0)
                sb.Append(((long)d).ToString(CultureInfo.InvariantCulture));
            else
                sb.Append(d.ToString("R", CultureInfo.InvariantCulture));
            sb.Append(';');
        }

        private static void AppendObject(StringBuilder sb, IEnumerable<string> keys, Func<string, object> get)
        {
            var sorted = keys.OrderBy(k => k, StringComparer.Ordinal).ToList();
            sb.Append('o').Append(sorted.Count.ToString(CultureInfo.InvariantCulture)).Append('{');
            foreach (string k in sorted)
            {
                AppendString(sb, k);
                AppendValue(sb, get(k));
            }
            sb.Append('}');
        }

        private static void AppendArray(StringBuilder sb, int count, Func<int, object> get)
        {
            sb.Append('a').Append(count.ToString(CultureInfo.InvariantCulture)).Append('[');
            for (int i = 0; i < count; i++) AppendValue(sb, get(i));
            sb.Append(']');
        }
    }
}
