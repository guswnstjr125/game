using System;
using System.Collections.Generic;

namespace DarkLegion.Core
{
    /// <summary>
    /// 콘텐츠 ID를 화면에 보일 이름으로 바꾸는 단일 조회 지점 (IMP-050C, RD-03 §8, TECH-01B TB-17).
    /// 공식 카탈로그에 있는 ID는 <c>displayName</c>만 쓴다. 카탈로그에 없는 레거시 전용 ID만 기존 이름 표를 쓴다.
    /// 상태만 예외로, 화면용 문구 <c>status.&lt;ID&gt;.name</c>이 있으면 <c>displayName</c>보다 먼저 쓴다 (DC-DAT-03).
    /// ID 모양으로 구분하지 않는다. 저주 <c>CUR_001~005</c>처럼 양쪽에 있는 ID도 공식이 권위다.
    /// </summary>
    public sealed class UiNameResolver
    {
        // 레거시 이름 표는 여기에서만 읽는다. 레거시 제거 때 이 표와 LoadLegacy를 함께 지운다.
        static readonly (string sheet, string id, string name)[] LegacySheets =
        {
            ("Cards_Master", "ID", "카드명"),
            ("Cards_Text", "Card_ID", "Name_KO"),
            ("Curse_Cards", "Curse_ID", "Name_KO"),
            ("Relics_MVP", "Relic_ID", "Name_KO"),
            ("Consumables", "CON_ID", "Name_KO"),
            ("Enemies_Master", "ENE_ID", "Name_KO")
        };

        readonly Dictionary<string, string> _official = new Dictionary<string, string>(StringComparer.Ordinal);
        readonly Dictionary<string, string> _legacy = new Dictionary<string, string>(StringComparer.Ordinal);
        readonly HashSet<string> _statusIds = new HashSet<string>(StringComparer.Ordinal);
        readonly UiMissingTextLog _log;
        readonly IUiTextSource _texts;

        /// <param name="texts">공식 문구 표(IMP-092 #388). 아직 없으면 null이며 상태도 <c>displayName</c>으로 보인다.</param>
        public UiNameResolver(ValidatedSchemaCatalog official, GameData legacy, UiMissingTextLog log, IUiTextSource texts = null)
        {
            if (official == null) throw new ArgumentNullException(nameof(official));
            if (legacy == null) throw new ArgumentNullException(nameof(legacy));
            _log = log ?? throw new ArgumentNullException(nameof(log));

            foreach (string table in SchemaTableNames.All)
                foreach (var row in official.RowsOf(table))
                    _official[row.Str("id")] = row.Str("displayName");
            foreach (var row in official.RowsOf(SchemaTableNames.StatusDef)) _statusIds.Add(row.Str("id"));
            _texts = texts;
            LoadLegacy(legacy);
        }

        public bool IsOfficial(string id) => !string.IsNullOrEmpty(id) && _official.ContainsKey(id);

        /// <summary>
        /// 공식 ID는 공식 이름, 이름이 비었으면 <c>[MISSING:ID]</c>. 레거시 전용 ID는 기존 이름.
        /// 어느 표에도 없는 ID는 기존 화면처럼 ID를 그대로, 빈 ID는 빈 문자열을 돌려준다.
        /// </summary>
        public string NameOf(string id)
        {
            if (string.IsNullOrEmpty(id)) return "";
            string name;
            if (_texts != null && _statusIds.Contains(id)
                && _texts.TryGetTemplate("status." + id + ".name", out name) && !string.IsNullOrWhiteSpace(name)) return name;
            if (_official.TryGetValue(id, out name))
                return string.IsNullOrWhiteSpace(name) ? _log.Missing(id, "공식 이름(displayName)이 없습니다.") : name;
            return _legacy.TryGetValue(id, out name) && name.Length > 0 ? name : id;
        }

        void LoadLegacy(GameData data)
        {
            foreach (var (sheet, id, name) in LegacySheets)
                foreach (var row in data.Rows(sheet))
                    _legacy[row.Str(id)] = row.Str(name);
            foreach (var row in data.Rows("Monsters_Master"))
                if (row.Str("MON_ID") == "MON_NEC_L1_007") _legacy["TOKEN_SKELETON"] = row.Str("Name_KO");
        }
    }
}
