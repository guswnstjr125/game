using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DarkLegion.Core;
using NUnit.Framework;

namespace DarkLegion.Tests.EditMode
{
    /// <summary>IMP-050C (#235) 2-B: 제품 화면이 쓰는 이름·설명 조회 묶음과 상태 이름의 공식 ID 연결.</summary>
    [Category("IMP_050C")]
    public class Imp050cDisplayTextTests
    {
        private sealed class FakeTexts : IUiTextSource
        {
            private readonly Dictionary<string, string> _map;
            public FakeTexts(Dictionary<string, string> map) { _map = map; }
            public bool TryGetTemplate(string key, out string template) => _map.TryGetValue(key, out template);
        }

        private readonly List<string> _records = new List<string>();

        [SetUp]
        public void SetUp() => _records.Clear();

        private static string ProductFolder()
        {
            string dir = TestContext.CurrentContext.TestDirectory;
            while (!string.IsNullOrEmpty(dir))
            {
                string product = Path.Combine(dir, "DarkLegion");
                if (Directory.Exists(Path.Combine(product, "OfficialCatalog"))) return product;
                dir = Directory.GetParent(dir)?.FullName;
            }
            throw new DirectoryNotFoundException("Repository root containing DarkLegion/OfficialCatalog not found.");
        }

        private static ValidatedSchemaCatalog OfficialSchema() =>
            OfficialProductCatalog.LoadRequired(Path.Combine(ProductFolder(), "OfficialCatalog")).Raw.Schema;

        private static GameData Existing() => GameData.FromJson(
            Directory.GetFiles(Path.Combine(ProductFolder(), "DesignData"), "*.json")
                .ToDictionary(Path.GetFileNameWithoutExtension, File.ReadAllText));

        private UiDisplayText Display(IUiTextSource officialTexts = null) =>
            new UiDisplayText(OfficialSchema(), Existing(), _records.Add, officialTexts);

        [Test]
        public void OfficialContent_ShowsNameOnly_LegacyContentKeepsIdBesideName()
        {
            var display = Display();
            Assert.AreEqual("뼈 병사", display.NameOf("RD15_C_NEC_NM01"));
            Assert.AreEqual("뼈 병사", display.NameWithLegacyId("RD15_C_NEC_NM01"));
            Assert.AreEqual("묘지 파수꾼", display.NameWithLegacyId("RD16-B1"));
            Assert.AreEqual("허무", display.NameWithLegacyId("CUR_001"));
            Assert.AreEqual(display.NameOf("NEC_MON_001") + " (NEC_MON_001)", display.NameWithLegacyId("NEC_MON_001"));
            Assert.AreEqual("해골 토큰", display.NameWithLegacyId("TOKEN_SKELETON"));
            Assert.AreEqual("", display.NameWithLegacyId(null));
        }

        [TestCase("NEC", "사령술사")]
        [TestCase("ELE", "원소술사")]
        [TestCase("BEA", "야수")]
        [TestCase("HOL", "성자")]
        [TestCase("NEU", "기존 이름")]
        public void ClassName_UsesOfficialClass_AndKeepsExistingNameForOthers(string classId, string expected)
        {
            Assert.AreEqual(expected, Display().ClassName(classId, "기존 이름"));
        }

        /// <summary>클래스 선택과 메타 성장은 같은 공식 이름을 쓴다. 공식 이름이 바뀌면 화면도 따라간다 (EXEC-04 F02).</summary>
        [Test]
        public void ClassScreens_ShareOfficialClassNames()
        {
            var official = OfficialSchema().RowsOf(SchemaTableNames.ClassDef)
                .ToDictionary(r => r.Str("id").Substring("CLASS.".Length), r => r.Str("displayName"));
            CollectionAssert.AreEquivalent(new[] { "NEC", "ELE", "BEA", "HOL" }, official.Keys);
            foreach (var pair in official) Assert.AreEqual(pair.Value, ClassSelectScreenSession.NameOf(pair.Key), pair.Key);

            var growth = new MetaGrowthScreenSession(MetaSaveDTO.New(), Display()).Unlocks().ToDictionary(r => r.UnlockId);
            Assert.AreEqual(official["NEC"], growth["NEC"].Name);
            foreach (string id in new[] { "ELE", "BEA", "HOL" })
            {
                Assert.AreEqual(official[id] + " 클래스", growth["UNL_CLASS_" + id].Name);
                Assert.AreEqual(official[id] + " 클래스로 5층 런을 시작할 수 있다.", growth["UNL_CLASS_" + id].Effect);
            }
            Assert.AreEqual("무속성 클래스", growth["UNL_CLASS_NEU"].Name, "공식 행이 없는 NEU는 기존 이름");

            var rows = SchemaTableNames.All.ToDictionary(t => t, t => (IReadOnlyList<DataRow>)(t == SchemaTableNames.ClassDef
                ? new[] { new DataRow(new Dictionary<string, object> { ["id"] = "CLASS.ELE", ["displayName"] = "바뀐 이름" }) } : new DataRow[0]));
            var changed = (ValidatedSchemaCatalog)Activator.CreateInstance(typeof(ValidatedSchemaCatalog),
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance, null,
                new object[] { rows, new Dictionary<StaticContentId, string>() }, null);
            var display = new UiDisplayText(changed, Existing(), _records.Add);
            Assert.AreEqual("바뀐 이름 클래스", new MetaGrowthScreenSession(MetaSaveDTO.New(), display).Unlocks().Single(r => r.UnlockId == "UNL_CLASS_ELE").Name);
        }

        [Test]
        public void ExistingDescriptions_AreReadThroughTextService()
        {
            var data = Existing();
            var display = Display();
            foreach (var row in data.Rows("Cards_Text")) Assert.AreEqual(row.Str("Text_KO"), display.CardDescription(row.Str("Card_ID")));
            foreach (var row in data.Rows("Relics_MVP")) Assert.AreEqual(row.Str("Text_KO"), display.RelicDescription(row.Str("Relic_ID")));
            foreach (var row in data.Rows("Consumables")) Assert.AreEqual(row.Str("Text_KO"), display.ConsumableDescription(row.Str("CON_ID")));
            foreach (var row in data.Rows("Curse_Cards"))
                Assert.AreEqual(row.Str("Effect").Replace("Exhaust.", "사용 후 소멸합니다."), display.CardDescription(row.Str("Curse_ID")));
            Assert.IsEmpty(_records);
        }

        /// <summary>공식 설명은 공식 문구 표(#388)가 생기기 전에는 요청하지 않는다. 화면이 [MISSING]으로 채워지지 않는다.</summary>
        [Test]
        public void OfficialDescriptions_AreNotRequestedBeforeOfficialTextTableExists()
        {
            var display = Display();
            foreach (var row in OfficialSchema().RowsOf(SchemaTableNames.CardDef).Where(r => !r.Str("id").StartsWith("CUR_")))
                Assert.AreEqual("", display.CardDescription(row.Str("id")));
            Assert.AreEqual("", display.RelicDescription("RD17-B01"));
            Assert.AreEqual("", display.CardDescription(null));
            Assert.IsEmpty(_records);
        }

        [Test]
        public void OfficialTextSource_WinsOverExistingText_AndBlankTextIsMissingOnce()
        {
            var display = Display(new FakeTexts(new Dictionary<string, string>
            {
                ["card.CUR_001.desc"] = "시험용 공식 설명",
                ["card.CUR_002.desc"] = " ",
                ["status.STATUS_BIND.name"] = "시험용 상태 이름"
            }));
            Assert.AreEqual("시험용 공식 설명", display.CardDescription("CUR_001"));
            for (int i = 0; i < 3; i++) Assert.AreEqual("[MISSING:card.CUR_002.desc]", display.CardDescription("CUR_002"));
            Assert.AreEqual("시험용 상태 이름", display.StatusName(new StatusView { OfficialId = "STATUS_BIND", Name = "Bind" }));
            Assert.AreEqual(1, _records.Count);
        }

        [Test]
        public void StatusName_UsesOfficialDisplayName_AndKeepsNameWhenNoOfficialRowExists()
        {
            var ids = new HashSet<string>(OfficialSchema().RowsOf(SchemaTableNames.StatusDef).Select(r => r.Str("id")));
            foreach (StatusType type in Enum.GetValues(typeof(StatusType)))
            {
                string id = StatusView.OfficialIdOf(type);
                if (type == StatusType.Taunt) Assert.IsNull(id, "도발은 공식 상태가 아니다");
                else CollectionAssert.Contains(ids, id);
            }
            Assert.AreEqual("Poison", Display().StatusName(new StatusView { OfficialId = "STATUS_POISON", Name = "x" }));
            Assert.AreEqual("Taunt", Display().StatusName(new StatusView { Name = "Taunt" }));
        }
    }
}
