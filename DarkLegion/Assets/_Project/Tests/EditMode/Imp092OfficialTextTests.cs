using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using DarkLegion.Core;
using NUnit.Framework;

namespace DarkLegion.Tests.EditMode
{
    /// <summary>IMP-092 (#388): 공식 문구 표 읽기, 공식 데이터 기반 인자 공급, 누락 처리.</summary>
    [Category("IMP_092")]
    public class Imp092OfficialTextTests
    {
        static ValidatedSchemaCatalog _schema;
        static GameData _existing;
        static OfficialTextCatalog _official;
        readonly List<string> _records = new List<string>();

        [OneTimeSetUp]
        public void LoadOnce()
        {
            string product = ProductFolder();
            _schema = OfficialProductCatalog.LoadRequired(Path.Combine(product, "OfficialCatalog")).Raw.Schema;
            _existing = GameData.FromJson(Directory.GetFiles(Path.Combine(product, "DesignData"), "*.json")
                .ToDictionary(Path.GetFileNameWithoutExtension, File.ReadAllText));
            _official = OfficialTextCatalog.Parse(File.ReadAllText(Path.Combine(product, OfficialTextCatalog.RelativePath)));
        }

        [SetUp]
        public void SetUp() => _records.Clear();

        static string ProductFolder()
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

        UiDisplayText Display(OfficialTextCatalog texts = null, ValidatedSchemaCatalog schema = null) =>
            new UiDisplayText(schema ?? _schema, _existing, _records.Add, texts ?? _official);

        static OfficialTextCatalog Texts(params string[] rows) => OfficialTextCatalog.Parse("{\"rows\":[" + string.Join(",", rows) + "]}");

        static string Row(string key, string ko, params string[] args) => "{\"key\":\"" + key + "\",\"ko\":\"" + ko + "\""
            + (args.Length == 0 ? "" : ",\"args\":[" + string.Join(",", args.Select(a => "\"" + a + "\"")) + "]") + "}";

        // ---- 읽기 ----

        [Test]
        public void OfficialFile_IsReadWithoutErrors()
        {
            Assert.IsEmpty(_official.Errors);
            Assert.Greater(_official.Keys.Count, 0);
        }

        [TestCase("")]
        [TestCase(null)]
        [TestCase("{")]
        [TestCase("[]")]
        [TestCase("{\"rows\":{}}")]
        [TestCase("{\"rows\":[]}")]
        [TestCase("{\"rows\":[1]}")]
        [TestCase("{\"rows\":[{\"ko\":\"문장\"}]}")]
        [TestCase("{\"rows\":[{\"key\":\"a.b\"}]}")]
        [TestCase("{\"rows\":[{\"key\":\"a.b\",\"ko\":\" \"}]}")]
        [TestCase("{\"rows\":[{\"key\":\"a.b\",\"ko\":3}]}")]
        [TestCase("{\"rows\":[{\"key\":\"a.b\",\"ko\":\"문장\",\"args\":\"x=y\"}]}")]
        [TestCase("{\"rows\":[{\"key\":\"a.b\",\"ko\":\"문장\",\"args\":[\"x\"]}]}")]
        [TestCase("{\"rows\":[{\"key\":\"a.b\",\"ko\":\"문장\",\"args\":[\"x=A/b\",\"x=A/c\"]}]}")]
        public void BrokenFile_ReportsError_AndNeverThrows(string json)
        {
            var texts = OfficialTextCatalog.Parse(json);
            Assert.IsNotEmpty(texts.Errors);
            Assert.IsFalse(texts.TryGetTemplate("a.b", out _), "잘못된 행은 문장으로 쓰지 않는다");
        }

        [Test]
        public void DuplicateKey_IsReported_AndNeitherSentenceIsShown()
        {
            var texts = Texts(Row("card.CUR_001.desc", "하나"), Row("card.CUR_001.desc", "둘"), Row("card.CUR_002.desc", "셋"));
            Assert.AreEqual(1, texts.Errors.Count);
            StringAssert.Contains("card.CUR_001.desc", texts.Errors[0]);
            Assert.AreEqual("[MISSING:card.CUR_001.desc]", Display(texts).CardDescription("CUR_001"));
            Assert.AreEqual("셋", Display(texts).CardDescription("CUR_002"));
        }

        // ---- 인자 ----

        [Test]
        public void EveryOfficialSentence_IsCompletedFromOfficialData()
        {
            var display = Display();
            foreach (string key in _official.Keys)
            {
                var runtime = _official.SourcesOf(key).Where(a => a.Value.StartsWith("@")).Select(a => (a.Key, (object)"7")).ToArray();
                string text = display.OfficialText(key, runtime);
                StringAssert.DoesNotContain("MISSING", text, key);
                StringAssert.DoesNotContain("{", text, key);
                Assert.IsFalse(Regex.IsMatch(text, "RD1\\d|STATUS_|CLASS\\.|EFF\\.|CUR_"), key + ": 내부 ID가 보인다 — " + text);
            }
            Assert.IsEmpty(_records);
        }

        // 기대 문장은 공식 데이터와 RD-15·RD-17 원문을 보고 손으로 적었다.
        [TestCase("card", "RD15_C_G07", "카드 2장 드로우.")]
        [TestCase("card", "RD15_C_G13", "지정한 적 하나에게 피해 2. 대상이 생존하면 화상 1 부여.")]
        [TestCase("card", "RD15_C_NEC_SK03", "적 몬스터가 하나면 중독 1, 둘 이상이면 모든 적 몬스터에게 각각 중독 2 부여. 보스 본체 제외.")]
        [TestCase("card", "RD15_C_HOL_SS01", "지정한 아군 하나의 HP 4 회복. 효과를 처리할 때 HP가 가득하면 회복 대신 보호막 3 부여.")]
        [TestCase("card", "RD15_C_ELE_SK03", "지정한 적 하나의 화상 최대 3 제거. 제거한 수치마다 지정한 아군 하나에게 보호막 2 부여.")]
        [TestCase("card", "RD15_C_BEA_SS01", "어린 늑대: 진화를 활성화. 활성화한 라운드를 빼고 2라운드 생존하면 진화. 그 밖의 아군: 최대 HP +2, ATK +1, 보호막 2 부여. 현재 HP는 늘지 않으며 최대 HP와 ATK는 사망 또는 전투 종료까지. 개체당 한 번.")]
        [TestCase("card", "RD15_C_G01", "특성 없음.")]
        [TestCase("card", "RD15_C_G09", "방어형 도발.")]
        [TestCase("card", "CUR_001", "플레이어에게 저주 피해 1. 보호막 먼저 흡수. 사용 후 소멸.")]
        [TestCase("relic", "RD17-N04", "아군의 직접 공격 기본 피해 +1. 라운드당 1회.")]
        [TestCase("relic", "RD17-B01", "적의 공격이나 스킬로 플레이어 또는 아군이 받는 피해 -1. 최소 피해 1, 처형과 지속 피해 제외. 전투당 1회.")]
        public void Description_UsesTheMeaningOfEachNumber(string kind, string id, string expected)
        {
            var display = Display();
            Assert.AreEqual(expected, kind == "card" ? display.CardDescription(id) : display.RelicDescription(id));
            Assert.IsEmpty(_records);
        }

        [Test]
        public void ElementImbue_NamesEveryFormAndEveryBonus()
        {
            string text = Display().CardDescription("RD15_C_ELE_SS01");
            foreach (string part in new[] { "하급 불의 정령·하급 물의 정령·하급 바람의 정령·하급 땅의 정령", "불은 ATK +1", "물은 보호막 4", "바람은 ATK +1과 보호막 2", "땅은 DEF +1" })
                StringAssert.Contains(part, text);
        }

        /// <summary>같은 카드의 두 수치를 서로 다른 값으로 바꾸면 각자의 자리만 바뀐다. 등장 순서로 끼워 넣지 않는다.</summary>
        [Test]
        public void ChangedData_ChangesOnlyTheMatchingPlace()
        {
            var changed = Rebuild((table, row) => row.Str("id") == "EFF.COM.G13" ? Change(row, "steps", 1, "amount", 9d) : row);
            Assert.AreEqual("지정한 적 하나에게 피해 2. 대상이 생존하면 화상 9 부여.", Display(schema: changed).CardDescription("RD15_C_G13"));
        }

        [Test]
        public void ReorderedSteps_AreMissing_NotSwapped()
        {
            var changed = Rebuild((table, row) => row.Str("id") == "EFF.COM.G13" ? ReverseSteps(row) : row);
            Assert.AreEqual("[MISSING:card.RD15_C_G13.desc]", Display(schema: changed).CardDescription("RD15_C_G13"));
        }

        [TestCase("amount=EFF.NONE/amount")]
        [TestCase("amount=EFF.COM.G02/nothing")]
        [TestCase("amount=EFF.COM.G13/branches.0.steps.0.amount")]
        [TestCase("amount=EFF.COM.G13/branches.0.steps.0:ApplyStatus.amount")]
        [TestCase("amount=EFF.COM.G13/branches.0.steps.9:Damage.amount")]
        [TestCase("amount=EFF.COM.G13/branches")]
        [TestCase("amount=EFF.COM.G02/targetScope")]
        [TestCase("amount=text:keyword.None.name")]
        [TestCase("amount=@실행 중 값")]
        public void UnresolvedArgument_ShowsMissingOnce_WithoutThrowing(string source)
        {
            var display = Display(Texts(Row("card.RD15_C_G02.desc", "피해 {amount}.", source)));
            for (int i = 0; i < 3; i++) Assert.AreEqual("[MISSING:card.RD15_C_G02.desc]", display.CardDescription("RD15_C_G02"));
            Assert.AreEqual(1, _records.Count);
        }

        [Test]
        public void RuntimeValue_FillsOnlyItsOwnSentence()
        {
            var texts = Texts(Row("ui.battle.reserve", "대기 적 {count}", "count=@남은 대기 적 수"));
            Assert.AreEqual("대기 적 3", Display(texts).OfficialText("ui.battle.reserve", ("count", 3)));
            Assert.AreEqual("[MISSING:ui.battle.reserve]", Display(texts).OfficialText("ui.battle.reserve"));
        }

        [Test]
        public void StatusNames_ComeFromTheTable_InSentencesAndLabels()
        {
            var texts = Texts(Row("status.STATUS_BURN.name", "시험 상태"), Row("card.RD15_C_ELE_SK01.desc", "{status} {amount}", "status=EFF.ELE.SK01/statusId", "amount=EFF.ELE.SK01/amount"));
            Assert.AreEqual("시험 상태 3", Display(texts).CardDescription("RD15_C_ELE_SK01"));
            Assert.AreEqual("시험 상태", Display(texts).StatusName(new StatusView { OfficialId = "STATUS_BURN", Name = "Burn" }));
        }

        // ---- 레거시와의 경계 ----

        [Test]
        public void OfficialCurses_NeverFallBackToExistingDescriptions()
        {
            var empty = Texts(Row("ui.battle.reserve_empty", "없음"));
            foreach (var row in _existing.Rows("Curse_Cards"))
                Assert.AreEqual("[MISSING:card." + row.Str("Curse_ID") + ".desc]", Display(empty).CardDescription(row.Str("Curse_ID")));
        }

        [Test]
        public void ExistingOnlyContent_KeepsItsDescription_EvenWithOfficialTable()
        {
            foreach (var row in _existing.Rows("Cards_Text")) Assert.AreEqual(row.Str("Text_KO"), Display().CardDescription(row.Str("Card_ID")));
            Assert.IsEmpty(_records);
        }

        // ---- 시험용 카탈로그 ----

        static ValidatedSchemaCatalog Rebuild(Func<string, DataRow, DataRow> edit) =>
            (ValidatedSchemaCatalog)Activator.CreateInstance(typeof(ValidatedSchemaCatalog), BindingFlags.NonPublic | BindingFlags.Instance, null, new object[]
            {
                SchemaTableNames.All.ToDictionary(t => t, t => (IReadOnlyList<DataRow>)_schema.RowsOf(t).Select(r => edit(t, r)).ToArray()),
                new Dictionary<StaticContentId, string>()
            }, null);

        static IReadOnlyDictionary<string, object> Branch(DataRow row)
        {
            row.TryGetRaw("branches", out object branches);
            return (IReadOnlyDictionary<string, object>)((IReadOnlyList<object>)branches)[0];
        }

        static DataRow WithSteps(DataRow row, IReadOnlyList<object> steps)
        {
            var branch = Branch(row).ToDictionary(p => p.Key, p => p.Value);
            branch["steps"] = steps;
            var copy = row.Columns.ToDictionary(c => c, c => { row.TryGetRaw(c, out object v); return v; });
            copy["branches"] = new object[] { branch };
            return new DataRow(copy);
        }

        static DataRow ReverseSteps(DataRow row) => WithSteps(row, ((IReadOnlyList<object>)Branch(row)["steps"]).Reverse().ToArray());

        static DataRow Change(DataRow row, string list, int index, string field, object value)
        {
            var steps = ((IReadOnlyList<object>)Branch(row)[list]).ToArray();
            var step = ((IReadOnlyDictionary<string, object>)steps[index]).ToDictionary(p => p.Key, p => p.Value);
            step[field] = value;
            steps[index] = step;
            return WithSteps(row, steps);
        }

        // ---- 상태 이름 (F10, DC-DAT-03) ----

        /// <summary>상태 이름은 문구 키가 있으면 그 문구, 없거나 비면 공식 displayName이다. 기존 이름 표로는 돌아가지 않는다.</summary>
        [Test]
        public void StatusName_FallsBackOnlyToOfficialDisplayName()
        {
            var burn = new StatusView { OfficialId = "STATUS_BURN", Name = "레거시" };
            Assert.AreEqual("화상", Display().StatusName(burn));
            Assert.AreEqual("Burn", Display(Texts()).StatusName(burn));
            Assert.AreEqual("Burn", Display(Texts(Row("status.STATUS_BURN.name", " "))).StatusName(burn));

            var legacy = GameData.FromJson(new Dictionary<string, string>
                { ["Curse_Cards"] = "{\"source\":\"시험\",\"rows\":[{\"Curse_ID\":\"STATUS_BURN\",\"Name_KO\":\"레거시 이름\"}]}" });
            Assert.AreEqual("Burn", new UiDisplayText(_schema, legacy, _records.Add, Texts()).StatusName(burn));
            Assert.IsEmpty(_records);
        }

        /// <summary>상태 설명에는 displayName 대체가 없다. 없거나 비면 누락으로 보인다.</summary>
        [Test]
        public void StatusDescription_IsMissing_WhenKeyIsAbsentOrBlank()
        {
            const string key = "status.STATUS_BURN.desc";
            Assert.AreEqual("[MISSING:" + key + "]", Display(Texts()).OfficialText(key));
            Assert.AreEqual("[MISSING:" + key + "]", Display(Texts(Row(key, " "))).OfficialText(key));
            Assert.AreEqual(2, _records.Count);
        }
    }
}
