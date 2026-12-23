using System;
using System.Collections.Generic;

namespace DarkLegion.Core
{
    /// <summary>
    /// 제품 화면이 쓰는 이름·문구 조회 묶음 (IMP-050C). 화면은 카탈로그나 이름 표를 직접 읽지 않는다.
    /// 제품 실행마다 하나를 만들어 누락 기록을 함께 쓴다.
    /// </summary>
    public sealed class UiDisplayText
    {
        readonly UiNameResolver _names;
        readonly IUiTextSource _source;
        readonly UiTextService _texts;

        /// <param name="officialTexts">공식 문구 표 (IMP-092 #388). 아직 없으면 null이고, 생기면 기존 설명보다 먼저 쓴다.</param>
        public UiDisplayText(ValidatedSchemaCatalog official, GameData existing, Action<string> write, IUiTextSource officialTexts = null)
        {
            var log = new UiMissingTextLog(write);
            _names = new UiNameResolver(official, existing, log, officialTexts);
            _source = new ProductTexts(officialTexts, existing);
            _texts = new UiTextService(_source, log);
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

        /// <summary>공식 상태는 이름 조회를 거친다. 공식 행이 없는 도발은 기존 이름을 쓴다.</summary>
        public string StatusName(StatusView status) => status.OfficialId == null ? status.Name : _names.NameOf(status.OfficialId);

        public string CardDescription(string id) => Description("card", id);
        public string RelicDescription(string id) => Description("relic", id);
        public string ConsumableDescription(string id) => Description("consumable", id);

        /// <summary>
        /// 문장이 있는 설명만 요청한다. 공식 설명은 아직 표가 없어 기존 화면처럼 설명 없이 보인다.
        /// 여기서 [MISSING]을 띄우면 모든 공식 카드가 누락 표시로 채워진다. 빠진 공식 설명은 #388의 완전성 검사가 잡는다.
        /// </summary>
        string Description(string kind, string id)
        {
            string key = kind + "." + id + ".desc";
            return _source.TryGetTemplate(key, out _) ? _texts.Get(key) : "";
        }

        /// <summary>공식 문구가 먼저, 없으면 DesignData에 이미 있는 설명. 레거시 제거 때 기존 설명 부분을 함께 지운다.</summary>
        sealed class ProductTexts : IUiTextSource
        {
            readonly IUiTextSource _official;
            readonly Dictionary<string, string> _existing = new Dictionary<string, string>(StringComparer.Ordinal);

            public ProductTexts(IUiTextSource official, GameData existing)
            {
                _official = official;
                Add(existing, "Cards_Text", "Card_ID", "Text_KO", "card");
                Add(existing, "Relics_MVP", "Relic_ID", "Text_KO", "relic");
                Add(existing, "Consumables", "CON_ID", "Text_KO", "consumable");
                foreach (var row in existing.Rows("Curse_Cards"))
                    _existing["card." + row.Str("Curse_ID") + ".desc"] = row.Str("Effect").Replace("Exhaust.", "사용 후 소멸합니다.");
            }

            void Add(GameData data, string sheet, string id, string text, string kind)
            {
                foreach (var row in data.Rows(sheet)) _existing[kind + "." + row.Str(id) + ".desc"] = row.Str(text);
            }

            public bool TryGetTemplate(string key, out string template) =>
                (_official != null && _official.TryGetTemplate(key, out template)) || _existing.TryGetValue(key, out template);
        }
    }
}
