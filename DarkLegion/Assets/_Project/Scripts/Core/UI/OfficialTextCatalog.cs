using System;
using System.Collections.Generic;

namespace DarkLegion.Core
{
    /// <summary>
    /// 공식 문구 표(<c>OfficialText/official_text_ko.json</c>)의 읽기 전용 묶음 (IMP-092, RD-18 §17).
    /// 화면 표시에만 쓴다. 공식 카탈로그 16종에 속하지 않고 콘텐츠 지문(DLCF1)에도 들어가지 않는다.
    /// 파일이 없거나 틀려도 예외를 던지지 않는다. 틀린 행은 빼고 <see cref="Errors"/>에 남기며, 화면은 <c>[MISSING:키]</c>로 보인다.
    /// </summary>
    public sealed class OfficialTextCatalog : IUiTextSource
    {
        /// <summary>Unity 프로젝트 폴더와 빌드 출력 폴더에서 같은 위치.</summary>
        public const string RelativePath = "OfficialText/official_text_ko.json";

        static readonly IReadOnlyDictionary<string, string> NoSources = new Dictionary<string, string>();

        readonly Dictionary<string, string> _templates = new Dictionary<string, string>(StringComparer.Ordinal);
        readonly Dictionary<string, IReadOnlyDictionary<string, string>> _sources =
            new Dictionary<string, IReadOnlyDictionary<string, string>>(StringComparer.Ordinal);
        readonly List<string> _errors = new List<string>();

        OfficialTextCatalog() { }

        public IReadOnlyCollection<string> Keys => _templates.Keys;
        public IReadOnlyList<string> Errors => _errors;

        /// <summary>파일을 읽지 못했을 때 쓰는 빈 표.</summary>
        public static OfficialTextCatalog Unavailable(string error)
        {
            var texts = new OfficialTextCatalog();
            texts._errors.Add(error);
            return texts;
        }

        public static OfficialTextCatalog Parse(string json)
        {
            object root;
            try
            {
                root = Json.Parse(json ?? "");
            }
            catch (FormatException error)
            {
                return Unavailable("공식 문구 표가 손상되었습니다. " + error.Message);
            }
            if (!(root is IReadOnlyDictionary<string, object> table) || !table.TryGetValue("rows", out object value)
                || !(value is IReadOnlyList<object> rows) || rows.Count == 0)
                return Unavailable("공식 문구 표에 rows 목록이 없거나 비어 있습니다.");

            var texts = new OfficialTextCatalog();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < rows.Count; i++) texts.Add(rows[i], i, seen);
            return texts;
        }

        public bool TryGetTemplate(string key, out string template)
        {
            template = null;
            return key != null && _templates.TryGetValue(key, out template);
        }

        /// <summary>문장의 인자 이름과 값의 출처. 출처 문법은 <see cref="OfficialTextArguments"/>가 읽는다.</summary>
        public IReadOnlyDictionary<string, string> SourcesOf(string key) =>
            key != null && _sources.TryGetValue(key, out var sources) ? sources : NoSources;

        void Add(object item, int index, HashSet<string> seen)
        {
            var row = item as IReadOnlyDictionary<string, object>;
            string key = Text(row, "key");
            if (string.IsNullOrWhiteSpace(key))
            {
                _errors.Add("rows[" + index + "]: 문구 키가 없습니다.");
                return;
            }
            if (!seen.Add(key))
            {
                _errors.Add(key + ": 같은 문구 키가 두 번 있습니다.");
                _templates.Remove(key);
                _sources.Remove(key);
                return;
            }
            string template = Text(row, "ko");
            if (string.IsNullOrWhiteSpace(template))
            {
                _errors.Add(key + ": 문구가 없거나 비어 있습니다.");
                return;
            }
            var sources = new Dictionary<string, string>(StringComparer.Ordinal);
            if (row.TryGetValue("args", out object args))
            {
                if (!(args is IReadOnlyList<object> list))
                {
                    _errors.Add(key + ": args가 목록이 아닙니다.");
                    return;
                }
                foreach (object entry in list)
                {
                    string text = entry as string ?? "";
                    int equal = text.IndexOf('=');
                    if (equal <= 0 || equal == text.Length - 1 || sources.ContainsKey(text.Substring(0, equal)))
                    {
                        _errors.Add(key + ": 인자 '" + text + "'가 '이름=출처' 형식이 아니거나 겹칩니다.");
                        return;
                    }
                    sources.Add(text.Substring(0, equal), text.Substring(equal + 1));
                }
            }
            _templates.Add(key, template);
            if (sources.Count > 0) _sources.Add(key, sources);
        }

        static string Text(IReadOnlyDictionary<string, object> row, string field) =>
            row != null && row.TryGetValue(field, out object value) ? value as string : null;
    }
}
