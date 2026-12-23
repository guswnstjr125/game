using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace DarkLegion.Core
{
    /// <summary>
    /// 문구 표가 적은 출처대로 공식 데이터에서 인자 값을 꺼낸다 (IMP-092, RD-18 §17). 수치를 계산하거나 순서로 짐작하지 않는다.
    /// <list type="bullet">
    /// <item><c>행ID/필드경로</c>: 배열 원소는 <c>순번:확인자</c>. 확인자가 데이터와 다르면 값을 주지 않는다.</item>
    /// <item><c>경로&gt;경로</c>: 앞 값이 가리키는 공식 행으로 옮겨 가서 읽는다. 목록이면 하나씩 옮긴다.</item>
    /// <item><c>text:문구키</c>: 다른 문구(키워드 이름).</item>
    /// <item><c>@의미</c>: 실행 중에 화면이 넘기는 값. 여기서는 채우지 않는다.</item>
    /// </list>
    /// 같은 규칙의 검사는 <c>tools/official_text.py</c>가 한다.
    /// </summary>
    sealed class OfficialTextArguments
    {
        readonly Dictionary<string, DataRow> _rows = new Dictionary<string, DataRow>(StringComparer.Ordinal);
        readonly Dictionary<string, (string name, object value)[]> _resolved = new Dictionary<string, (string, object)[]>(StringComparer.Ordinal);
        readonly OfficialTextCatalog _texts;
        readonly Func<string, string> _nameOf;

        public OfficialTextArguments(ValidatedSchemaCatalog official, OfficialTextCatalog texts, Func<string, string> nameOf)
        {
            foreach (string table in SchemaTableNames.All)
                foreach (var row in official.RowsOf(table))
                    _rows[row.Str("id")] = row;
            _texts = texts;
            _nameOf = nameOf;
        }

        /// <summary>찾지 못한 인자는 뺀다. 문장을 만드는 쪽이 누락으로 표시하고 기록한다.</summary>
        public (string name, object value)[] Of(string key)
        {
            if (!_resolved.TryGetValue(key, out var args))
                _resolved[key] = args = _texts.SourcesOf(key)
                    .Select(pair => (pair.Key, value: (object)Resolve(pair.Value))).Where(arg => arg.value != null).ToArray();
            return args;
        }

        string Resolve(string source)
        {
            if (source.StartsWith("@", StringComparison.Ordinal)) return null;
            if (source.StartsWith("text:", StringComparison.Ordinal))
                return _texts.TryGetTemplate(source.Substring("text:".Length), out string text) ? text : null;
            int slash = source.IndexOf('/');
            if (slash <= 0) return null;
            string[] paths = source.Substring(slash + 1).Split('>');
            object value = Read(source.Substring(0, slash), paths[0]);
            foreach (string path in paths.Skip(1))
                value = value is IReadOnlyList<object> ids ? ids.Select(id => Read(id as string, path)).ToArray() : Read(value as string, path);
            return Display(value);
        }

        object Read(string id, string path)
        {
            if (id == null || !_rows.TryGetValue(id, out var row)) return null;
            string[] segments = path.Split('.');
            if (!row.TryGetRaw(segments[0], out object value)) return null;
            foreach (string segment in segments.Skip(1)) value = Step(value, segment);
            return value;
        }

        static object Step(object value, string segment)
        {
            if (value is IReadOnlyDictionary<string, object> fields) return fields.TryGetValue(segment, out object field) ? field : null;
            if (!(value is IReadOnlyList<object> items)) return null;
            int colon = segment.IndexOf(':');
            string number = colon < 0 ? segment : segment.Substring(0, colon);
            if (!int.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out int index) || index >= items.Count) return null;
            return TagOf(items[index]) == (colon < 0 ? null : segment.Substring(colon + 1)) ? items[index] : null;
        }

        /// <summary>배열 원소가 무엇인지 확인하는 표시. 단계 순서가 바뀐 데이터에서 다른 수치를 집지 않게 한다.</summary>
        static string TagOf(object item)
        {
            if (!(item is IReadOnlyDictionary<string, object> fields)) return null;
            foreach (string field in new[] { "op", "stepKind", "monsterId" })
                if (fields.TryGetValue(field, out object kind)) return kind as string;
            if (fields.TryGetValue("option", out object option)) return "opt" + Convert.ToString(option, CultureInfo.InvariantCulture);
            return fields.TryGetValue("when", out object when) && when is IReadOnlyDictionary<string, object> conditions && conditions.Count > 0
                ? string.Join("+", conditions.OrderBy(pair => pair.Key, StringComparer.Ordinal).Select(pair => Convert.ToString(pair.Value, CultureInfo.InvariantCulture)))
                : null;
        }

        string Display(object value)
        {
            if (value is IReadOnlyList<object> list)
            {
                var parts = list.Select(Display).ToArray();
                return parts.Length == 0 || parts.Contains(null) ? null : string.Join("·", parts);
            }
            if (value is string id) return _rows.ContainsKey(id) ? _nameOf(id) : null;
            return value is double || value is long || value is int ? Convert.ToString(value, CultureInfo.InvariantCulture) : null;
        }
    }
}
