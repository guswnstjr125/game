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

        /// <summary>EXEC-03에서 조건을 바로잡은 문장. 같은 능력의 카드와 몬스터는 같은 문장을 쓴다.</summary>
        [TestCase("처형 공격. 도발을 우선해 정한 아군 몬스터 하나의 현재 HP가 최대 HP의 1/2 이하이면 HP를 모두 없앰(보호막 무시). 아니면 그 대상에게 기본 공격. 아군 몬스터가 없으면 기본 공격. 처형된 몬스터의 반격도 적용.", "boss.BP.BOSS.B4.step.3", "boss.BP.BOSS.B4.step.6", "boss.BP.BOSS.B4.step.9")]
        [TestCase("모든 아군 몬스터와 플레이어에게 피해 4. 반격할 수 없음. 두 번째 페이즈로 이미 바뀌었으면 대신 기본 공격.", "boss.BP.BOSS.B5.step.4")]
        [TestCase("융합 결과 카드를 뺀 손패의 다른 카드 1장을 무작위로 소멸. 소멸할 수 있는 다른 카드가 없으면 사용 불가. 사용 후 소멸.", "card.CUR_005.desc")]
        [TestCase("진화가 진행 중인 지정한 아군 하나의 진화 진행도 +1. 이번 라운드에 소환했거나 현재 단계의 진행도를 다 채운 아군은 지정 불가. 진화 단계당 한 번. 바로 진화하지는 않음. 사용 후 소멸.", "card.RD15_C_BEA_GK01.desc")]
        [TestCase("방어형 도발. 플레이어 턴 시작 시 자신에게 보호막 4 부여. 진화 전에는 전투당 2회, 진화 전후를 합쳐 전투당 3회. 진화: 소환한 라운드를 빼고 2라운드 생존하면 태고의 베히모스.", "monster.RD15_M_BEA_TP02.desc")]
        [TestCase("방어형 도발. 플레이어 턴 시작 시 자신에게 보호막 4 부여. 진화 전에는 전투당 2회, 진화 전후를 합쳐 전투당 3회. 진화: 소환한 라운드를 빼고 2라운드 생존하면 태고의 베히모스. 전투당 손패에서 1회 직접 사용.", "card.RD15_C_BEA_TP02.desc")]
        [TestCase("직접 공격을 받은 뒤 자신과 공격한 적이 모두 살아 있으면 그 적에게 화상 2 부여. 라운드당 2회.", "card.RD15_C_ELE_FS04.desc", "monster.RD15_M_ELE_FS04.desc")]
        [TestCase("직접 공격을 받은 뒤 자신과 공격한 적이 모두 살아 있으면 그 적에게 화상 3 부여. 라운드당 2회, 전투당 3회. 플레이어 턴 시작 시 자신에게 보호막 4 부여. 전투당 3회. 전투당 횟수는 재소환·부활해도 합산.", "monster.RD15_M_ELE_TP02.desc")]
        [TestCase("직접 공격을 받은 뒤 자신과 공격한 적이 모두 살아 있으면 그 적에게 화상 3 부여. 라운드당 2회, 전투당 3회. 플레이어 턴 시작 시 자신에게 보호막 4 부여. 전투당 3회. 전투당 횟수는 재소환·부활해도 합산. 전투당 손패에서 1회 직접 사용.", "card.RD15_C_ELE_TP02.desc")]
        [TestCase("플레이어 턴 시작 시 회복할 수 있는 다른 아군 중 HP가 가장 많이 줄어든 하나(같으면 먼저 등장한 아군)의 HP 2 회복. 전투당 2회.", "card.RD15_C_HOL_NM07.desc", "monster.RD15_M_HOL_NM07.desc")]
        [TestCase("자신이 부활하면 회복할 수 있는 다른 아군 중 HP가 가장 많이 줄어든 하나(같으면 먼저 등장한 아군)의 HP 4 회복.", "card.RD15_C_HOL_NM15.desc", "monster.RD15_M_HOL_NM15.desc")]
        [TestCase("소환 시 다른 모든 아군 몬스터의 HP 3 회복. 전투당 1회. 플레이어 턴 시작 시 회복할 수 있는 다른 아군 중 HP가 가장 많이 줄어든 하나(같으면 먼저 등장한 아군)의 HP 4 회복. 전투당 3회. 전투당 횟수는 재소환·부활해도 합산.", "monster.RD15_M_HOL_TP02.desc")]
        [TestCase("소환 시 다른 모든 아군 몬스터의 HP 3 회복. 전투당 1회. 플레이어 턴 시작 시 회복할 수 있는 다른 아군 중 HP가 가장 많이 줄어든 하나(같으면 먼저 등장한 아군)의 HP 4 회복. 전투당 3회. 전투당 횟수는 재소환·부활해도 합산. 전투당 손패에서 1회 직접 사용.", "card.RD15_C_HOL_TP02.desc")]
        [TestCase("직접 공격 1회. 공격한 대상이 살아 있으면 취약 1라운드 부여. 전투당 1회, 취약 기간이 늘어나지 않으면 횟수를 쓰지 않음. 취약 기간이 늘어났을 때 성전 압박 상태가 없으면 함께 부여하며 다음 전투부터 적용. 첫 행동은 공격 대신 사슬 사제 1기 소환. 전투당 1회.", "enemy.RD16-L4.desc")]
        [TestCase("내 피를 바친다 (HP 8 잃음, 노드 버프 하나 획득. HP가 남지 않으면 버프 없이 패배)", "event.EVT_BLOOD_ALTAR.opt1.label")]
        [TestCase("군단의 피를 바친다 (고른 카드 1장 영구 제거, 노드 버프 하나 획득. 덱에 카드가 남지 않으면 버프 없이 패배)", "event.EVT_BLOOD_ALTAR.opt2.label")]
        [TestCase("카드를 바친다 (고른 카드 1장 영구 제거, 골드 +15. 덱에 카드가 남지 않으면 골드 없이 패배)", "event.EVT_FORGOTTEN_SHRINE.opt2.label")]
        [TestCase("피로 산다 (HP 4 잃음, 무작위 카드 1장 획득. HP가 남지 않으면 카드 없이 패배)", "event.EVT_WANDER_MERCHANT.opt2.label")]
        [TestCase("할 일을 마쳤으면 턴을 종료하세요. 남은 손패는 버린 더미로 갑니다. 다만 휘발 카드는 소멸하고 임시 카드는 사라지며, 아직 쓰지 않은 융합 결과 카드는 손패에 남습니다. 이어서 적이 행동합니다.", "guide.T07.body")]
        [TestCase("전투에서 이기면 보상을 받습니다. 카드가 덱에 맞지 않으면 건너뛰어도 됩니다. 다만 3층 보스의 카드 보상은 반드시 하나를 골라야 하고, 5층 보스를 이기면 보상 없이 런이 끝납니다.", "guide.T09.body")]
        [TestCase("사용하면 다음 플레이어 턴 시작에 같은 카드의 임시 복제 한 장을 손패에 추가. 손패가 가득 차 있으면 복제는 바로 제거되며 다음 턴으로 미뤄지지 않음. 복제는 사용하거나 턴이 끝나면 제거되고, 다시 복제되지 않음.", "keyword.Echo.desc")]
        [TestCase("사용하면 바로 발동하지 않고 설치됨. 조건이 맞으면 설치한 순서대로 발동하고 버린 더미로 이동. 소멸 키워드가 있는 함정은 발동하면 소멸 영역으로 이동. 기한이 지난 함정은 발동하지 않고 버린 더미로 이동. 동시에 3장까지 설치 가능하며 전투가 끝나면 사라짐.", "keyword.Trap.desc")]
        [TestCase("중독 피해를 받기 직전, 중독 수치가 가장 큰 아군 몬스터(같으면 먼저 등장한 아군)의 중독 1 제거. 전투당 1회.", "relic.RD17-B02.desc")]
        [TestCase("카드를 사용하면 카드 1장 드로우. 전투당 1회. 손패가 가득 차 있으면 드로우하지 않고 횟수도 쓰지 않음.", "relic.RD17-N03.desc")]
        [TestCase("카드로 보호막 부여 시 그 수치 +1. 대상이 여럿이면 보호막 수치를 더 늘릴 수 있는 아군 중 가장 먼저 등장한 하나에만 적용. 라운드당 1회. 실제로 늘어나지 않으면 횟수를 쓰지 않음.", "relic.RD17-N05.desc")]
        [TestCase("아군 몬스터가 피해로 사망하면 카드 1장 드로우. 토큰과 처형 포함, 희생과 융합 제외. 전투당 1회. 손패가 가득 차 있으면 드로우하지 않고 횟수도 쓰지 않음.", "relic.RD17-N07.desc")]
        public void CorrectedSentence_StatesTheOfficialCondition(string expected, params string[] keys)
        {
            var display = Display();
            foreach (string key in keys) Assert.AreEqual(expected, display.OfficialText(key), key);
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
