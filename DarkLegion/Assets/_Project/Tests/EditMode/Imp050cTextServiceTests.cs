using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using DarkLegion.Core;
using NUnit.Framework;

namespace DarkLegion.Tests.EditMode
{
    /// <summary>
    /// IMP-050C (#235) 1단계 집중 시험: 문구 조립(TXT), 공식 이름 조회(NAM), 책임 경계와 폰트 원본 보호.
    /// 문구는 시험 안에서만 쓰는 작은 표를 주입한다. 공식 문구 표는 IMP-092(#388)가 만든다.
    /// </summary>
    [Category("IMP_050C")]
    public class Imp050cTextServiceTests
    {
        private sealed class FakeTexts : IUiTextSource
        {
            private readonly Dictionary<string, string> _map;
            public FakeTexts(Dictionary<string, string> map) { _map = map; }
            public bool TryGetTemplate(string key, out string template) => _map.TryGetValue(key, out template);
        }

        private List<string> _records;
        private UiMissingTextLog _log;
        private UiTextService _texts;

        [SetUp]
        public void SetUp()
        {
            _records = new List<string>();
            _log = new UiMissingTextLog(_records.Add);
            _texts = new UiTextService(new FakeTexts(new Dictionary<string, string>
            {
                ["ui.test.plain"] = "턴 종료",
                ["ui.test.one"] = "피해 {amount}",
                ["ui.test.two"] = "{card} 사용: 피해 {amount}, 다시 {amount}",
                ["ui.test.empty"] = "",
                ["ui.test.blank"] = "  ",
                ["ui.test.null"] = null,
                ["ui.test.open"] = "피해 {amount",
                ["ui.test.close"] = "피해 amount}",
                ["ui.test.noname"] = "피해 {}",
                ["ui.test.nested"] = "피해 {a{b}}"
            }), _log);
        }

        // ---- 문구 조립 ----

        [Test]
        public void TXT_01_02_KnownKeyWithoutArguments_ReturnsSentence()
        {
            Assert.AreEqual("턴 종료", _texts.Get("ui.test.plain"));
            Assert.IsEmpty(_records);
        }

        [Test]
        public void TXT_03_SingleArgument_IsInserted()
        {
            Assert.AreEqual("피해 7", _texts.Get("ui.test.one", ("amount", 7)));
            Assert.IsEmpty(_records);
        }

        [Test]
        public void TXT_04_MultipleArguments_AreInsertedByNameNotOrder()
        {
            Assert.AreEqual("뼈 병사 사용: 피해 3, 다시 3", _texts.Get("ui.test.two", ("amount", 3), ("card", "뼈 병사")));
            Assert.IsEmpty(_records);
        }

        [Test]
        public void TXT_04_ArgumentValueContainingBraces_IsNotExpandedAgain()
        {
            Assert.AreEqual("{amount} 사용: 피해 3, 다시 3", _texts.Get("ui.test.two", ("card", "{amount}"), ("amount", 3)));
            Assert.IsEmpty(_records);
        }

        [Test]
        public void TXT_05_UnknownKey_ShowsMissingMarker()
        {
            Assert.AreEqual("[MISSING:ui.test.unknown]", _texts.Get("ui.test.unknown"));
            Assert.AreEqual("[MISSING:]", _texts.Get(null));
            Assert.AreEqual(2, _records.Count);
        }

        [TestCase("ui.test.empty")]
        [TestCase("ui.test.blank")]
        [TestCase("ui.test.null")]
        public void TXT_06_EmptySentence_IsMissing(string key)
        {
            Assert.AreEqual("[MISSING:" + key + "]", _texts.Get(key));
            Assert.AreEqual(1, _records.Count);
        }

        [TestCase("ui.test.open")]
        [TestCase("ui.test.close")]
        [TestCase("ui.test.noname")]
        [TestCase("ui.test.nested")]
        public void TXT_07_BrokenTemplate_ShowsMissingMarkerWithoutThrowing(string key)
        {
            Assert.AreEqual("[MISSING:" + key + "]", _texts.Get(key, ("amount", 1), ("a", 1), ("b", 1)));
            Assert.AreEqual(1, _records.Count);
        }

        [Test]
        public void TXT_08_MissingOrNullArgument_ShowsMissingMarkerAndNamesArgument()
        {
            Assert.AreEqual("[MISSING:ui.test.two]", _texts.Get("ui.test.two", ("card", "뼈 병사")));
            Assert.AreEqual("[MISSING:ui.test.one]", _texts.Get("ui.test.one", ("amount", null)));
            Assert.AreEqual("[MISSING:ui.test.one]", _texts.Get("ui.test.one", null));
            Assert.AreEqual(2, _records.Count);
            Assert.IsTrue(_records.All(r => r.Contains("amount")), string.Join("\n", _records));
        }

        [Test]
        public void TXT_08_UnusedArgument_KeepsSentenceAndRecordsOnce()
        {
            for (int i = 0; i < 3; i++)
                Assert.AreEqual("턴 종료", _texts.Get("ui.test.plain", ("amount", 1)));
            Assert.AreEqual(1, _records.Count);
            StringAssert.Contains("amount", _records[0]);
        }

        [Test]
        public void TXT_09_SameMissingKey_IsRecordedOnce()
        {
            for (int i = 0; i < 100; i++) _texts.Get("ui.test.unknown");
            Assert.AreEqual(1, _records.Count);
            StringAssert.Contains("ui.test.unknown", _records[0]);
        }

        [Test]
        public void TXT_10_DifferentMissingKeys_AreRecordedSeparately()
        {
            _texts.Get("ui.test.unknown1");
            _texts.Get("ui.test.unknown2");
            _texts.Get("ui.test.unknown1");
            Assert.AreEqual(2, _records.Count);
        }

        [Test]
        public void TXT_11_12_MissingAndKnownKeys_DoNotAffectEachOther()
        {
            Assert.AreEqual("피해 1", _texts.Get("ui.test.one", ("amount", 1)));
            Assert.AreEqual("[MISSING:ui.test.unknown]", _texts.Get("ui.test.unknown"));
            Assert.AreEqual("피해 2", _texts.Get("ui.test.one", ("amount", 2)));
            Assert.AreEqual("[MISSING:ui.test.one]", _texts.Get("ui.test.one"));
            Assert.AreEqual("피해 3", _texts.Get("ui.test.one", ("amount", 3)));
        }

        [Test]
        public void NewLog_StartsWithoutPreviousRecords()
        {
            _texts.Get("ui.test.unknown");
            new UiTextService(new FakeTexts(new Dictionary<string, string>()), new UiMissingTextLog(_records.Add)).Get("ui.test.unknown");
            Assert.AreEqual(2, _records.Count, "기록 범위는 로그 객체 하나이며 전역 상태를 두지 않는다");
        }

        // ---- 이름 조회 ----

        private static string RepoRoot()
        {
            string dir = TestContext.CurrentContext.TestDirectory;
            while (!string.IsNullOrEmpty(dir))
            {
                if (Directory.Exists(Path.Combine(dir, "DarkLegion", "OfficialCatalog"))) return dir;
                dir = Directory.GetParent(dir)?.FullName;
            }
            throw new DirectoryNotFoundException("Repository root containing DarkLegion/OfficialCatalog not found.");
        }

        private static ValidatedSchemaCatalog OfficialSchema() =>
            OfficialProductCatalog.LoadRequired(Path.Combine(RepoRoot(), "DarkLegion", "OfficialCatalog")).Raw.Schema;

        private static GameData LegacyData() => GameData.FromJson(
            Directory.GetFiles(Path.Combine(RepoRoot(), "DarkLegion", "DesignData"), "*.json")
                .ToDictionary(Path.GetFileNameWithoutExtension, File.ReadAllText));

        private static DataRow Row(params (string column, object value)[] cells) =>
            new DataRow(cells.ToDictionary(c => c.column, c => c.value));

        /// <summary>실제 카탈로그 검증은 빈 이름을 거부한다. 누락 처리는 시험용 행으로만 재현한다.</summary>
        private static ValidatedSchemaCatalog SchemaWithCards(params DataRow[] cards) => new ValidatedSchemaCatalog(
            SchemaTableNames.All.ToDictionary(t => t, t => (IReadOnlyList<DataRow>)(t == SchemaTableNames.CardDef ? cards : new DataRow[0])),
            new Dictionary<StaticContentId, string>());

        private static GameData LegacyCards(params DataRow[] rows) => new GameData(new DataSheet("Cards_Text", null, rows));

        [Test]
        public void NAM_01_to_04_EveryOfficialRow_ShowsDisplayName()
        {
            var schema = OfficialSchema();
            var names = new UiNameResolver(schema, LegacyData(), _log);
            int rows = 0;
            foreach (string table in SchemaTableNames.All)
            {
                foreach (var row in schema.RowsOf(table))
                {
                    Assert.AreEqual(row.Str("displayName"), names.NameOf(row.Str("id")), table + " " + row.Str("id"));
                    rows++;
                }
            }
            Assert.Greater(rows, 0);
            Assert.IsEmpty(_records);
        }

        [TestCase("RD15_C_NEC_NM01", "뼈 병사")]
        [TestCase("RD15_M_BEA_EV01", "우두머리 늑대")]
        [TestCase("RD16-B1", "묘지 파수꾼")]
        [TestCase("BP.BOSS.B1", "묘지 파수꾼 패턴")]
        [TestCase("CLASS.BEA", "야수")]
        [TestCase("RD17-B01", "묘지 열쇠")]
        [TestCase("EVT_BLOOD_ALTAR", "피의 제단")]
        [TestCase("NB.ALLY_ATK", "전열의 기세")]
        public void NAM_01_to_04_KnownOfficialNames(string id, string expected)
        {
            Assert.AreEqual(expected, new UiNameResolver(OfficialSchema(), LegacyData(), _log).NameOf(id));
        }

        [Test]
        public void NAM_05_OfficialNameWinsOverLegacyName_ForSharedId()
        {
            var names = new UiNameResolver(
                SchemaWithCards(Row(("id", "CUR_001"), ("displayName", "공식 이름"))),
                LegacyCards(Row(("Card_ID", "CUR_001"), ("Name_KO", "옛 이름"))), _log);
            Assert.AreEqual("공식 이름", names.NameOf("CUR_001"));
        }

        [TestCase(null)]
        [TestCase("")]
        [TestCase(" ")]
        public void NAM_06_07_OfficialIdWithoutName_IsMissing_EvenWhenLegacyNameExists(string displayName)
        {
            var names = new UiNameResolver(
                SchemaWithCards(Row(("id", "CUR_001"), ("displayName", displayName))),
                LegacyCards(Row(("Card_ID", "CUR_001"), ("Name_KO", "옛 이름"))), _log);
            Assert.AreEqual("[MISSING:CUR_001]", names.NameOf("CUR_001"));
            Assert.AreEqual(1, _records.Count);
        }

        [Test]
        public void NAM_08_LegacyOnlyIds_KeepExistingNames()
        {
            var legacy = LegacyData();
            var names = new UiNameResolver(OfficialSchema(), legacy, _log);
            foreach (var (sheet, idColumn, nameColumn) in new[]
                     {
                         ("Cards_Master", "ID", "카드명"), ("Cards_Text", "Card_ID", "Name_KO"), ("Relics_MVP", "Relic_ID", "Name_KO"),
                         ("Consumables", "CON_ID", "Name_KO"), ("Enemies_Master", "ENE_ID", "Name_KO")
                     })
            {
                Assert.IsNotEmpty(legacy.Rows(sheet), sheet);
                foreach (var row in legacy.Rows(sheet))
                    Assert.AreEqual(row.Str(nameColumn), names.NameOf(row.Str(idColumn)), sheet + " " + row.Str(idColumn));
            }
            Assert.AreEqual("해골 토큰", names.NameOf("TOKEN_SKELETON"));
            Assert.IsEmpty(_records);
        }

        [Test]
        public void NAM_08_UnknownOrEmptyId_KeepsExistingDisplay()
        {
            var names = new UiNameResolver(OfficialSchema(), LegacyData(), _log);
            Assert.AreEqual("NOT_IN_ANY_TABLE", names.NameOf("NOT_IN_ANY_TABLE"));
            Assert.AreEqual("", names.NameOf(null));
            Assert.AreEqual("", names.NameOf(""));
        }

        [Test]
        public void NAM_09_10_MixedLookups_RecordEachMissingOnce_AndKeepWorking()
        {
            var names = new UiNameResolver(SchemaWithCards(
                    Row(("id", "C1"), ("displayName", "첫째")), Row(("id", "C2"), ("displayName", "")), Row(("id", "C3"))),
                LegacyCards(Row(("Card_ID", "L1"), ("Name_KO", "옛 카드"))), _log);
            for (int i = 0; i < 5; i++)
            {
                Assert.AreEqual("첫째", names.NameOf("C1"));
                Assert.AreEqual("[MISSING:C2]", names.NameOf("C2"));
                Assert.AreEqual("[MISSING:C3]", names.NameOf("C3"));
                Assert.AreEqual("옛 카드", names.NameOf("L1"));
            }
            Assert.AreEqual(2, _records.Count);
        }

        /// <summary>DC-DAT-03: 상태는 화면용 문구 status.&lt;ID&gt;.name이 있으면 그것을, 없으면 displayName을 쓴다. 시험 문구는 제품 데이터가 아니다.</summary>
        [Test]
        public void NAM_11_StatusName_UsesStatusTextFirst_ThenDisplayName()
        {
            var texts = new FakeTexts(new Dictionary<string, string>
            {
                ["status.STATUS_BIND.name"] = "시험용 상태 이름",
                ["status.STATUS_BURN.name"] = " ",
                ["status.CUR_001.name"] = "쓰면 안 되는 문구"
            });
            var names = new UiNameResolver(OfficialSchema(), LegacyData(), _log, texts);
            Assert.AreEqual("시험용 상태 이름", names.NameOf("STATUS_BIND"));
            Assert.AreEqual("Burn", names.NameOf("STATUS_BURN"), "빈 문구는 없는 것과 같다");
            Assert.AreEqual("회복 불가", names.NameOf("STATUS_CANNOT_HEAL"));
            Assert.AreEqual("허무", names.NameOf("CUR_001"), "상태가 아닌 공식 콘텐츠는 displayName만 쓴다");
            Assert.IsEmpty(_records);
        }

        // ---- 책임 경계와 폰트 원본 ----

        [Test]
        public void CoreRules_DoNotUseTextOrNameServices()
        {
            string core = Path.Combine(RepoRoot(), "DarkLegion", "Assets", "_Project", "Scripts", "Core");
            string ui = Path.Combine(core, "UI") + Path.DirectorySeparatorChar;
            var types = new[] { nameof(UiTextService), nameof(UiNameResolver), nameof(IUiTextSource), nameof(UiMissingTextLog), nameof(UiDisplayText) };
            var offenders = Directory.GetFiles(core, "*.cs", SearchOption.AllDirectories)
                .Where(f => !f.StartsWith(ui, StringComparison.Ordinal))
                .Where(f => { string source = File.ReadAllText(f); return types.Any(source.Contains); });
            Assert.IsEmpty(offenders);
        }

        [TestCase("NotoSansKR-Regular.otf", "69975a0ac8472717870aefeab0a4d52739308d90856b9955313b2ad5e0148d68")]
        [TestCase("NotoSansKR-Bold.otf", "5a6ceb287ed2fc6cfc6213144ebea68cbd94b20fc9eb873d8486493bf02d9bda")]
        [TestCase("LICENSE.txt", "6a73f9541c2de74158c0e7cf6b0a58ef774f5a780bf191f2d7ec9cc53efe2bf2")]
        public void FontSources_MatchApprovedHashes(string file, string expected)
        {
            byte[] bytes = File.ReadAllBytes(Path.Combine(FontDirectory(), file));
            // Windows 체크아웃은 텍스트 줄 끝을 CRLF로 바꿀 수 있다. 저장소 원본은 LF다.
            if (file.EndsWith(".txt", StringComparison.Ordinal)) bytes = bytes.Where(b => b != (byte)'\r').ToArray();
            using (var sha = SHA256.Create())
                Assert.AreEqual(expected, BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant());
        }

        [Test]
        public void FontCopyrightNotice_IsShippedNextToLicense()
        {
            StringAssert.Contains("© 2014-2021 Adobe (http://www.adobe.com/).", File.ReadAllText(Path.Combine(FontDirectory(), "COPYRIGHT.txt")));
        }

        private static string FontDirectory() =>
            Path.Combine(RepoRoot(), "DarkLegion", "Assets", "_Project", "Fonts", "NotoSansKR");
    }
}
