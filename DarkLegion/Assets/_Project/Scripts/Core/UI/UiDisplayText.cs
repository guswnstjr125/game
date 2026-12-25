using System;
using System.Collections.Generic;
using System.Linq;

namespace DarkLegion.Core
{
    /// <summary>
    /// 제품 화면이 쓰는 이름·문구 조회 묶음 (IMP-050C). 화면은 카탈로그나 이름 표를 직접 읽지 않는다.
    /// 제품 실행마다 하나를 만들어 누락 기록을 함께 쓴다.
    /// </summary>
    public sealed class UiDisplayText
    {
        readonly UiNameResolver _names;
        readonly ExistingTexts _existing;
        readonly UiTextService _existingTexts;
        readonly UiTextService _officialTexts;
        readonly OfficialTextArguments _arguments;

        /// <param name="officialTexts">공식 문구 표 (IMP-092 #388). 없으면 공식 설명은 모두 누락 표시가 된다.</param>
        public UiDisplayText(ValidatedSchemaCatalog official, GameData existing, Action<string> write, OfficialTextCatalog officialTexts = null)
        {
            var log = new UiMissingTextLog(write);
            officialTexts ??= OfficialTextCatalog.Unavailable("공식 문구 표가 없습니다.");
            _names = new UiNameResolver(official, existing, log, officialTexts);
            _existing = new ExistingTexts(existing);
            _existingTexts = new UiTextService(_existing, log);
            _officialTexts = new UiTextService(officialTexts, log);
            _arguments = new OfficialTextArguments(official, officialTexts, _names.NameOf);
        }

        public string NameOf(string id) => _names.NameOf(id);

        /// <summary>공식 콘텐츠는 이름만 보인다. 레거시 카드는 기존 화면처럼 이름 옆에 ID를 함께 보인다.</summary>
        public string NameWithLegacyId(string id)
        {
            string name = _names.NameOf(id);
            return string.IsNullOrEmpty(id) || id == "TOKEN_SKELETON" || _names.IsOfficial(id) ? name : name + " (" + id + ")";
        }

        /// <summary>공식 카탈로그에 있는 클래스는 공식 이름, 없는 클래스는 기존 이름.</summary>
        public string ClassName(string classId, string existingName) =>
            _names.IsOfficial("CLASS." + classId) ? _names.NameOf("CLASS." + classId) : existingName;

        /// <summary>공식 상태는 이름 조회를, 공식 전투의 도발은 공식 문구를 거친다. 레거시 전투의 도발은 기존 이름을 쓴다.</summary>
        public string StatusName(StatusView status) => status.TextKey != null ? OfficialText(status.TextKey)
            : status.OfficialId == null ? status.Name : _names.NameOf(status.OfficialId);

        public string CardDescription(string id) => Description("card", id);
        public string RelicDescription(string id) => Description("relic", id);
        public string ConsumableDescription(string id) => Description("consumable", id);

        /// <summary>
        /// 공식 문구 표의 문장. 수치와 이름은 표가 적은 출처대로 공식 데이터에서 채운다.
        /// 실행 중에만 아는 값(표의 <c>@의미</c>)은 화면이 <paramref name="runtime"/>으로 넘긴다.
        /// </summary>
        public string OfficialText(string key, params (string name, object value)[] runtime) =>
            _officialTexts.Get(key, _arguments.Of(key).Concat(runtime).ToArray());

        /// <summary>전투 기록 한 줄의 문장 (PNL-02). 문구가 없는 사건은 <c>[MISSING:키]</c>로 보인다.</summary>
        public string LogText(BattleLogLine line)
        {
            var args = line.Args.Select(a => (a.Name, (object)(a.TextKey != null ? OfficialText(a.TextKey) : a.DefinitionId != null ? NameOf(a.DefinitionId) : a.Text))).ToArray();
            string text = OfficialText(line.Key, args);
            if (line.StarterChange != null)
            {
                string label = line.Args[0].DefinitionId switch
                {
                    RelicIds.StarterCrown => "소환 비용",
                    RelicIds.StarterCore => "다음 턴 크리스탈",
                    RelicIds.StarterToken => "뽑은 카드 비용",
                    RelicIds.StarterScripture => "회복과 보호막 합계",
                    _ => throw new InvalidOperationException()
                };
                return text + " · " + label + " " + line.StarterChange;
            }
            return (line.Automatic ? OfficialText("log.auto_attack") + " · " : "") + text;
        }

        /// <summary>
        /// 공식 콘텐츠는 공식 문구만 쓴다. 문구가 없으면 기존 설명으로 돌리지 않고 [MISSING:키]로 보인다.
        /// 공식 여부는 카탈로그에 있는지로 정한다. 저주 CUR_001~005처럼 양쪽에 있는 ID도 공식이다.
        /// </summary>
        string Description(string kind, string id)
        {
            string key = kind + "." + id + ".desc";
            if (_names.IsOfficial(id)) return OfficialText(key);
            return _existing.TryGetTemplate(key, out _) ? _existingTexts.Get(key) : "";
        }

        /// <summary>DesignData에 이미 있는 레거시 전용 설명. 레거시 제거 때 함께 지운다.</summary>
        sealed class ExistingTexts : IUiTextSource
        {
            readonly Dictionary<string, string> _texts = new Dictionary<string, string>(StringComparer.Ordinal);

            public ExistingTexts(GameData data)
            {
                Add(data, "Cards_Text", "Card_ID", "card");
                Add(data, "Relics_MVP", "Relic_ID", "relic");
                Add(data, "Consumables", "CON_ID", "consumable");
            }

            void Add(GameData data, string sheet, string id, string kind)
            {
                foreach (var row in data.Rows(sheet)) _texts[kind + "." + row.Str(id) + ".desc"] = row.Str("Text_KO");
            }

            public bool TryGetTemplate(string key, out string template) => _texts.TryGetValue(key, out template);
        }
    }
}
