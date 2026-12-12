using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace DarkLegion.Core
{
    /// <summary>
    /// 외부 라이브러리 없는 JSON 읽기 (`38` §2 형식, #35 Unity 비의존 부분).
    /// Core는 UnityEngine·패키지를 참조하지 않으므로(noEngineReferences) Unity와 dotnet 테스트에서 같은 코드로 읽는다.
    /// 결과: 객체 → Dictionary&lt;string, object&gt;(키 순서 유지), 배열 → List&lt;object&gt;, 문자열, 숫자 → double, true/false, null.
    /// 형식 오류(같은 객체 안의 중복 키, 끝 뒤의 문자 포함)는 위치와 함께 FormatException.
    /// Unity 에디터 임포터도 이 코드로 읽는다 (`01` D-74). 그래서 dotnet 대조 테스트가 Unity가 읽는 값을 그대로 검증한다.
    /// </summary>
    public static class Json
    {
        public static object Parse(string text)
        {
            return Parse(text, false);
        }

        /// <summary>Save 파일처럼 long 정수 정밀도가 필요한 JSON을 읽는다. 기존 데이터 JSON 동작은 유지한다.</summary>
        public static object ParseExactIntegers(string text)
        {
            return Parse(text, true);
        }

        private static object Parse(string text, bool exactIntegers)
        {
            if (text == null) throw new System.FormatException("JSON: null text");
            var p = new Parser(text, exactIntegers);
            p.SkipWhitespace();
            var value = p.ReadValue();
            p.SkipWhitespace();
            if (!p.AtEnd) throw p.Error("trailing characters");
            return value;
        }

        private sealed class Parser
        {
            // RFC 8259 §6. \d는 ASCII 밖의 숫자도 잡으므로 [0-9]를 쓴다.
            private static readonly Regex JsonNumber = new Regex(@"^-?(0|[1-9][0-9]*)(\.[0-9]+)?([eE][+-]?[0-9]+)?\z");

            private readonly string _s;
            private readonly bool _exactIntegers;
            private int _i;

            public Parser(string s, bool exactIntegers)
            {
                _s = s;
                _exactIntegers = exactIntegers;
            }

            public bool AtEnd => _i >= _s.Length;

            public System.FormatException Error(string message) => new System.FormatException($"JSON: {message} at {_i}");

            public void SkipWhitespace()
            {
                while (_i < _s.Length && (_s[_i] == ' ' || _s[_i] == '\t' || _s[_i] == '\n' || _s[_i] == '\r')) _i++;
            }

            private char Peek()
            {
                if (AtEnd) throw Error("unexpected end");
                return _s[_i];
            }

            private void Expect(char c)
            {
                if (Peek() != c) throw Error($"expected '{c}'");
                _i++;
            }

            public object ReadValue()
            {
                switch (Peek())
                {
                    case '{': return ReadObject();
                    case '[': return ReadArray();
                    case '"': return ReadString();
                    case 't': return ReadWord("true", true);
                    case 'f': return ReadWord("false", false);
                    case 'n': return ReadWord("null", null);
                    default: return ReadNumber();
                }
            }

            private object ReadWord(string word, object value)
            {
                if (string.CompareOrdinal(_s, _i, word, 0, word.Length) != 0) throw Error($"expected {word}");
                _i += word.Length;
                return value;
            }

            private Dictionary<string, object> ReadObject()
            {
                var o = new Dictionary<string, object>();
                Expect('{');
                SkipWhitespace();
                if (Peek() == '}')
                {
                    _i++;
                    return o;
                }
                while (true)
                {
                    SkipWhitespace();
                    string key = ReadString();
                    if (o.ContainsKey(key)) throw Error($"duplicate key \"{key}\"");
                    SkipWhitespace();
                    Expect(':');
                    SkipWhitespace();
                    o[key] = ReadValue();
                    SkipWhitespace();
                    if (Peek() == ',')
                    {
                        _i++;
                        continue;
                    }
                    Expect('}');
                    return o;
                }
            }

            private List<object> ReadArray()
            {
                var a = new List<object>();
                Expect('[');
                SkipWhitespace();
                if (Peek() == ']')
                {
                    _i++;
                    return a;
                }
                while (true)
                {
                    SkipWhitespace();
                    a.Add(ReadValue());
                    SkipWhitespace();
                    if (Peek() == ',')
                    {
                        _i++;
                        continue;
                    }
                    Expect(']');
                    return a;
                }
            }

            private string ReadString()
            {
                Expect('"');
                var sb = new StringBuilder();
                while (true)
                {
                    char c = Peek();
                    _i++;
                    if (c == '"') return sb.ToString();
                    if (c != '\\')
                    {
                        if (_exactIntegers && c < ' ') throw Error("unescaped control character");
                        sb.Append(c);
                        continue;
                    }
                    char e = Peek();
                    _i++;
                    switch (e)
                    {
                        case '"': sb.Append('"'); break;
                        case '\\': sb.Append('\\'); break;
                        case '/': sb.Append('/'); break;
                        case 'b': sb.Append('\b'); break;
                        case 'f': sb.Append('\f'); break;
                        case 'n': sb.Append('\n'); break;
                        case 'r': sb.Append('\r'); break;
                        case 't': sb.Append('\t'); break;
                        case 'u':
                            if (_i + 4 > _s.Length) throw Error("bad \\u escape");
                            if (!int.TryParse(_s.Substring(_i, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int code)) throw Error("bad \\u escape");
                            sb.Append((char)code);
                            _i += 4;
                            break;
                        default: throw Error($"bad escape \\{e}");
                    }
                }
            }

            private object ReadNumber()
            {
                int start = _i;
                if (!AtEnd && _s[_i] == '-') _i++;
                while (!AtEnd && (char.IsDigit(_s[_i]) || _s[_i] == '.' || _s[_i] == 'e' || _s[_i] == 'E' || _s[_i] == '+' || _s[_i] == '-')) _i++;
                if (_i == start) throw Error("unexpected character");
                string token = _s.Substring(start, _i - start);
                // double.TryParse·long.TryParse는 "+1", "01.5", ".5", "1."도 읽는다. 저장 파일은 JSON 숫자 문법만 받는다.
                if (_exactIntegers && !JsonNumber.IsMatch(token)) throw Error($"bad number {token}");
                if (_exactIntegers && token.IndexOfAny(new[] { '.', 'e', 'E' }) < 0)
                {
                    if (long.TryParse(token, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long integer)) return integer;
                    throw Error($"integer out of range {token}");
                }
                if (!double.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out double v)) throw Error($"bad number {token}");
                return v;
            }
        }
    }

    /// <summary>시트 한 행 (`38` §2: 열 이름 = Excel 1행 머리글). null·없는 열은 기본값을 돌려준다.</summary>
    public sealed class DataRow
    {
        private readonly IReadOnlyDictionary<string, object> _values;

        public DataRow(IReadOnlyDictionary<string, object> values)
        {
            _values = values ?? new Dictionary<string, object>();
        }

        public IEnumerable<string> Columns => _values.Keys;

        /// <summary>값이 있다 (null이 아니다).</summary>
        public bool Has(string column) => _values.TryGetValue(column, out var v) && v != null;

        /// <summary>컬럼 키가 행에 존재하는지 여부(null 값 포함). 생략과 명시적 null을 구분한다.</summary>
        public bool ContainsColumn(string column) => column != null && _values.ContainsKey(column);

        /// <summary>묵시적 형변환 없이 원본 JSON 값을 읽는다 (`RD-18` §5·§11).</summary>
        public bool TryGetRaw(string column, out object value)
        {
            if (column != null && _values.TryGetValue(column, out value)) return true;
            value = null;
            return false;
        }

        /// <summary>
        /// 검증 완료 카탈로그용 깊은 불변 복제본을 만든다.
        /// 원본 Dictionary·중첩 배열·중첩 객체의 참조를 끊고 읽기 전용 컬렉션으로 동결한다.
        /// </summary>
        internal DataRow DeepCopyFrozen()
        {
            var copy = new Dictionary<string, object>(_values.Count, System.StringComparer.Ordinal);
            foreach (var kv in _values)
            {
                copy[kv.Key] = FreezeValue(kv.Value);
            }
            return new DataRow(new System.Collections.ObjectModel.ReadOnlyDictionary<string, object>(copy));
        }

        private static object FreezeValue(object value)
        {
            if (value == null || value is string || value is double || value is long || value is int || value is bool)
            {
                return value;
            }
            if (value is IReadOnlyList<object> roList)
            {
                var arr = new object[roList.Count];
                for (int i = 0; i < roList.Count; i++) arr[i] = FreezeValue(roList[i]);
                return new System.Collections.ObjectModel.ReadOnlyCollection<object>(arr);
            }
            if (value is IList<object> list)
            {
                var arr = new object[list.Count];
                for (int i = 0; i < list.Count; i++) arr[i] = FreezeValue(list[i]);
                return new System.Collections.ObjectModel.ReadOnlyCollection<object>(arr);
            }
            if (value is IReadOnlyDictionary<string, object> roDict)
            {
                var dictCopy = new Dictionary<string, object>(roDict.Count, System.StringComparer.Ordinal);
                foreach (var kv in roDict) dictCopy[kv.Key] = FreezeValue(kv.Value);
                return new System.Collections.ObjectModel.ReadOnlyDictionary<string, object>(dictCopy);
            }
            if (value is IDictionary<string, object> dict)
            {
                var dictCopy = new Dictionary<string, object>(dict.Count, System.StringComparer.Ordinal);
                foreach (var kv in dict) dictCopy[kv.Key] = FreezeValue(kv.Value);
                return new System.Collections.ObjectModel.ReadOnlyDictionary<string, object>(dictCopy);
            }
            return value;
        }

        public bool IsNumber(string column) => _values.TryGetValue(column, out var v) && v is double;

        public string Str(string column)
        {
            if (!_values.TryGetValue(column, out var v) || v == null) return "";
            if (v is double d) return d.ToString(CultureInfo.InvariantCulture);
            if (v is bool b) return b ? "true" : "false";
            return v as string ?? v.ToString();
        }

        public double Num(string column, double fallback = 0) => _values.TryGetValue(column, out var v) && v is double d ? d : fallback;

        public int Int(string column, int fallback = 0) => _values.TryGetValue(column, out var v) && v is double d ? (int)System.Math.Round(d) : fallback;

        public bool Bool(string column) => _values.TryGetValue(column, out var v) && v is bool b && b;
    }

    /// <summary>export_game_data.py가 쓴 시트 하나 (`{"source": …, "rows": […]}`).</summary>
    public sealed class DataSheet
    {
        public string Name { get; }
        public string Source { get; }
        public IReadOnlyList<DataRow> Rows { get; }

        public DataSheet(string name, string source, IReadOnlyList<DataRow> rows)
        {
            Name = name;
            Source = source ?? "";
            Rows = rows ?? new List<DataRow>();
        }

        public static DataSheet FromJson(string name, string json)
        {
            bool typedEffects = name == SchemaTableNames.EffectDef;
            object parsed = typedEffects ? Json.ParseExactIntegers(json) : Json.Parse(json);
            if (!(parsed is Dictionary<string, object> root) || !(root.TryGetValue("rows", out var rowsObj) && rowsObj is List<object> rows))
            {
                throw new System.FormatException($"{name}: expected {{\"source\", \"rows\"}}");
            }
            if (root.TryGetValue("source", out var src) && src != null && !(src is string))
            {
                throw new System.FormatException($"{name}: source는 문자열이어야 합니다");
            }
            var list = new List<DataRow>(rows.Count);
            foreach (var r in rows)
            {
                if (!(r is Dictionary<string, object> d)) throw new System.FormatException($"{name}: row is not an object");
                if (typedEffects)
                {
                    // 기존 행의 스칼라 수치 계약은 유지하고 branches 내부에서 정수 토큰과 실수 토큰을 구분한다.
                    foreach (string key in new List<string>(d.Keys))
                        if (d[key] is long integer) d[key] = (double)integer;
                }
                list.Add(new DataRow(d));
            }
            return new DataSheet(name, root.TryGetValue("source", out var s) ? s as string : "", list);
        }
    }
}
