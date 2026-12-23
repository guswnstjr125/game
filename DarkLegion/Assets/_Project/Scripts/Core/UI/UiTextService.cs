using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace DarkLegion.Core
{
    /// <summary>문구 키로 한국어 문장 틀을 찾는 경계. 공식 문구 표 로더(IMP-092 #388)가 구현한다.</summary>
    public interface IUiTextSource
    {
        bool TryGetTemplate(string key, out string template);
    }

    /// <summary>
    /// 누락 표식과 기록 (RD-18 §17, RD-20 §13 RV-20-13). 같은 대상은 이 객체가 사는 동안 한 번만 기록한다.
    /// 표시 계층이 제품 실행마다 하나를 만들어 문구와 이름 조회에 함께 넘긴다. 실제 출력은 <c>write</c>가 맡는다.
    /// </summary>
    public sealed class UiMissingTextLog
    {
        readonly Action<string> _write;
        readonly HashSet<string> _recorded = new HashSet<string>(StringComparer.Ordinal);

        public UiMissingTextLog(Action<string> write)
        {
            _write = write ?? throw new ArgumentNullException(nameof(write));
        }

        /// <summary>대상을 처음 만났을 때만 기록하고 화면에 보일 <c>[MISSING:대상]</c>을 돌려준다.</summary>
        internal string Missing(string target, string reason)
        {
            string marker = "[MISSING:" + target + "]";
            if (_recorded.Add(marker)) _write(marker + " " + reason);
            return marker;
        }

        /// <summary>문장은 보일 수 있지만 호출이 틀린 경우. 누락과 따로 한 번만 기록한다.</summary>
        internal void Warn(string target, string reason)
        {
            if (_recorded.Add(target)) _write(target + ": " + reason);
        }
    }

    /// <summary>
    /// 키와 인자로 화면 문장을 만드는 표시용 서비스 (IMP-050C, DC-DAT-03, DR-05). UnityEngine에 의존하지 않는다.
    /// 전투·런 규칙은 이 서비스를 쓰지 않는다. 인자는 이미 확정된 값이며 여기서 수치를 계산하지 않는다.
    /// 완성할 수 없는 문장은 예외 대신 <c>[MISSING:키]</c>로 보인다.
    /// </summary>
    public sealed class UiTextService
    {
        readonly IUiTextSource _source;
        readonly UiMissingTextLog _log;

        public UiTextService(IUiTextSource source, UiMissingTextLog log)
        {
            _source = source ?? throw new ArgumentNullException(nameof(source));
            _log = log ?? throw new ArgumentNullException(nameof(log));
        }

        /// <summary>문장 틀의 <c>{이름}</c>을 같은 이름의 인자로 바꾼다. 인자 순서는 상관없다.</summary>
        public string Get(string key, params (string name, object value)[] args)
        {
            if (string.IsNullOrEmpty(key) || !_source.TryGetTemplate(key, out string template) || string.IsNullOrWhiteSpace(template))
                return _log.Missing(key, "문구가 없거나 비어 있습니다.");

            var values = new Dictionary<string, object>(StringComparer.Ordinal);
            foreach (var (name, value) in args ?? Array.Empty<(string, object)>())
                if (!string.IsNullOrEmpty(name)) values[name] = value;

            var used = new HashSet<string>(StringComparer.Ordinal);
            var text = new StringBuilder(template.Length);
            for (int i = 0; i < template.Length; i++)
            {
                char c = template[i];
                if (c == '}') return _log.Missing(key, "문장 틀의 중괄호가 맞지 않습니다.");
                if (c != '{')
                {
                    text.Append(c);
                    continue;
                }
                int end = template.IndexOfAny(new[] { '{', '}' }, i + 1);
                if (end <= i + 1 || template[end] == '{') return _log.Missing(key, "문장 틀의 중괄호가 맞지 않습니다.");
                string name = template.Substring(i + 1, end - i - 1);
                if (!values.TryGetValue(name, out object value) || value == null)
                    return _log.Missing(key, "인자 '" + name + "'가 없습니다.");
                text.Append(Convert.ToString(value, CultureInfo.InvariantCulture));
                used.Add(name);
                i = end;
            }

            foreach (string name in values.Keys)
                if (!used.Contains(name)) _log.Warn(key, "쓰지 않은 인자 '" + name + "'가 있습니다.");
            return text.ToString();
        }
    }
}
