using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Xml.Linq;
using DarkLegion.Core;
using NUnit.Framework;

namespace DarkLegion.Tests.EditMode
{
    /// <summary>
    /// IMP-038 (#190) 공식 클래스 및 시작 덱 staging 계약.
    /// 기대값은 RD-15 R3-A, RD-18 §16.1, RD-18 부록 등록표, RD-13 §2, RD-20 표시명에서 가져온다.
    /// </summary>
    [Category("IMP_038")]
    public class Imp038ClassStartDeckDataContractTests
    {
        private const int StartHp = 80;
        private const int StartCrystal = 3;
        private const int StartDeckSize = 10;
        private const int StartHand = 5;

        private static readonly string[] PlayableClassIds = { "CLASS.NEC", "CLASS.ELE", "CLASS.BEA", "CLASS.HOL" };

        private static Dictionary<string, StaticContentKind> Registry()
        {
            return new Dictionary<string, StaticContentKind>(StringComparer.Ordinal)
            {
                ["CLASS.NEC"] = StaticContentKind.Class,
                ["CLASS.ELE"] = StaticContentKind.Class,
                ["CLASS.BEA"] = StaticContentKind.Class,
                ["CLASS.HOL"] = StaticContentKind.Class,
                ["RD15_M_NEC_SM01"] = StaticContentKind.AllyMonster,
                ["RD15_M_ELE_SM01"] = StaticContentKind.AllyMonster,
                ["RD15_M_BEA_SM01"] = StaticContentKind.AllyMonster,
                ["RD15_M_HOL_SM01"] = StaticContentKind.AllyMonster,
                ["RD15_C_NEC_SM01"] = StaticContentKind.Card,
                ["RD15_C_ELE_NM04"] = StaticContentKind.Card,
                ["RD15_C_ELE_NM05"] = StaticContentKind.Card,
                ["RD15_C_ELE_NM06"] = StaticContentKind.Card,
                ["RD15_C_ELE_NM07"] = StaticContentKind.Card,
                ["EVO.BEA.00"] = StaticContentKind.EvolutionPath,
                ["EFF.NEC.BLOOD_MARK"] = StaticContentKind.Effect,
                ["POOL.START.NEC"] = StaticContentKind.Pool,
                ["RD17-S01"] = StaticContentKind.Relic,
                ["RD17-S02"] = StaticContentKind.Relic,
                ["RD17-S03"] = StaticContentKind.Relic,
                ["RD17-S04"] = StaticContentKind.Relic,
            };
        }

        private static string FindRepoRoot()
        {
            foreach (string start in new[] { TestContext.CurrentContext.TestDirectory, Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
            {
                var dir = new DirectoryInfo(start);
                while (dir != null)
                {
                    if (File.Exists(Path.Combine(dir.FullName, "DarkLegion", "CatalogStaging", "classes.xlsx")))
                        return dir.FullName;
                    dir = dir.Parent;
                }
            }
            Assert.Fail("classes.xlsx를 찾을 수 없습니다.");
            return null;
        }

        private static string ClassesPath() => Path.Combine(FindRepoRoot(), "DarkLegion", "CatalogStaging", "classes.xlsx");

        internal static Dictionary<string, List<Dictionary<string, object>>> ReadWorkbook(string path)
        {
            var sheets = new Dictionary<string, List<Dictionary<string, object>>>(StringComparer.Ordinal);
            using (var zip = ZipFile.OpenRead(path))
            {
                var shared = ReadSharedStrings(zip);
                var workbook = LoadXml(zip, "xl/workbook.xml");
                var rels = LoadXml(zip, "xl/_rels/workbook.xml.rels");
                XNamespace main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
                XNamespace relNs = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
                XNamespace pkg = "http://schemas.openxmlformats.org/package/2006/relationships";
                var targets = rels.Root.Elements(pkg + "Relationship")
                    .ToDictionary(e => (string)e.Attribute("Id"), e => (string)e.Attribute("Target"), StringComparer.Ordinal);
                foreach (var sheet in workbook.Root.Element(main + "sheets").Elements(main + "sheet"))
                {
                    string name = (string)sheet.Attribute("name");
                    string rid = (string)sheet.Attribute(relNs + "id");
                    string target = targets[rid].Replace('\\', '/').TrimStart('/');
                    if (!target.StartsWith("xl/", StringComparison.Ordinal))
                        target = "xl/" + target;
                    sheets[name] = ReadSheet(zip, target, shared);
                }
            }
            return sheets;
        }

        private static XDocument LoadXml(ZipArchive zip, string entryName)
        {
            var entry = zip.GetEntry(entryName);
            Assert.IsNotNull(entry, entryName);
            using (var stream = entry.Open())
                return XDocument.Load(stream);
        }

        private static List<string> ReadSharedStrings(ZipArchive zip)
        {
            var list = new List<string>();
            var entry = zip.GetEntry("xl/sharedStrings.xml");
            if (entry == null) return list;
            XNamespace main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
            using (var stream = entry.Open())
            {
                var doc = XDocument.Load(stream);
                foreach (var si in doc.Root.Elements(main + "si"))
                    list.Add(string.Concat(si.Descendants(main + "t").Select(t => t.Value)));
            }
            return list;
        }

        private static List<Dictionary<string, object>> ReadSheet(ZipArchive zip, string entryName, List<string> shared)
        {
            XNamespace main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
            var doc = LoadXml(zip, entryName);
            var rows = doc.Root.Element(main + "sheetData").Elements(main + "row").ToList();
            Assert.IsNotEmpty(rows);
            var header = new List<string>();
            var result = new List<Dictionary<string, object>>();
            bool first = true;
            foreach (var row in rows)
            {
                var cells = new Dictionary<int, (string type, string value, bool formula)>();
                foreach (var cell in row.Elements(main + "c"))
                {
                    string refr = (string)cell.Attribute("r") ?? "";
                    int col = ColumnIndex(refr);
                    string type = (string)cell.Attribute("t") ?? "n";
                    bool formula = cell.Element(main + "f") != null || type == "e";
                    string value;
                    if (type == "s")
                    {
                        int idx = int.Parse(cell.Element(main + "v").Value, CultureInfo.InvariantCulture);
                        value = shared[idx];
                    }
                    else if (type == "inlineStr")
                    {
                        value = string.Concat(cell.Descendants(main + "t").Select(t => t.Value));
                    }
                    else if (type == "b")
                    {
                        value = cell.Element(main + "v")?.Value == "1" ? "true" : "false";
                    }
                    else
                    {
                        value = cell.Element(main + "v")?.Value;
                    }
                    cells[col] = (type, value, formula);
                }
                if (first)
                {
                    int max = cells.Count == 0 ? -1 : cells.Keys.Max();
                    for (int i = 0; i <= max; i++)
                        header.Add(cells.ContainsKey(i) ? cells[i].value : "");
                    first = false;
                    continue;
                }
                var dict = new Dictionary<string, object>(StringComparer.Ordinal);
                bool any = false;
                foreach (var kv in cells)
                {
                    Assert.IsFalse(kv.Value.formula, "수식 또는 오류 셀이 있습니다.");
                    if (kv.Key >= header.Count || string.IsNullOrEmpty(kv.Value.value)) continue;
                    string key = header[kv.Key];
                    object parsed = kv.Value.value;
                    if (kv.Value.type == "n" || kv.Value.type == null)
                    {
                        if (double.TryParse(kv.Value.value, NumberStyles.Float, CultureInfo.InvariantCulture, out double number))
                            parsed = number;
                    }
                    else if (kv.Value.value.StartsWith("[", StringComparison.Ordinal))
                    {
                        // IMP-040C D-1 · IMP-041B D-1: EvolutionPathDef.outcomes·BossPatternDef.steps도 객체 배열이므로 branches와 같이 JSON으로 읽는다.
                        // IMP-043B D-02: EventDef.choices도 선택지 객체 배열이다 (RD-18 §6.16).
                        // eligibleFloors(RelicDef·EventDef)는 내보내기와 같이 수치 배열로 읽는다 (기존 문자열 배열 + NormalizeIntArrays 결과와 같은 double 값).
                        parsed = key == "branches" || key == "outcomes" || key == "steps" || key == "choices"
                            ? Json.ParseExactIntegers(kv.Value.value)
                            : key == "eligibleFloors" ? Json.Parse(kv.Value.value) : ParseStringArray(kv.Value.value);
                    }
                    if (kv.Value.type == "b") parsed = kv.Value.value == "true";
                    dict[key] = parsed;
                    any = true;
                }
                if (any) result.Add(dict);
            }
            return result;
        }

        private static IReadOnlyList<object> ParseStringArray(string json)
        {
            var items = new List<object>();
            string inner = json.Trim();
            Assert.IsTrue(inner.StartsWith("[", StringComparison.Ordinal) && inner.EndsWith("]", StringComparison.Ordinal), json);
            inner = inner.Substring(1, inner.Length - 2).Trim();
            if (inner.Length == 0) return items;
            foreach (string part in inner.Split(','))
            {
                string token = part.Trim().Trim('"');
                items.Add(token);
            }
            return items;
        }

        private static int ColumnIndex(string cellRef)
        {
            int n = 0;
            foreach (char c in cellRef)
            {
                if (c < 'A' || c > 'Z') break;
                n = n * 26 + (c - 'A' + 1);
            }
            return n - 1;
        }

        private static DataRow ToRow(Dictionary<string, object> source)
        {
            return new DataRow(new Dictionary<string, object>(source, StringComparer.Ordinal));
        }

        private static CatalogStagingDocument LoadDocument()
        {
            var sheets = ReadWorkbook(ClassesPath());
            var tables = new Dictionary<string, IReadOnlyList<DataRow>>(StringComparer.Ordinal);
            foreach (var kv in sheets)
                tables[kv.Key] = kv.Value.Select(ToRow).ToArray();
            return new CatalogStagingDocument("classes.xlsx", tables);
        }

        private static CatalogStagingDocument Mutate(Action<Dictionary<string, List<DataRow>>> edit)
        {
            var sheets = ReadWorkbook(ClassesPath());
            var tables = new Dictionary<string, List<DataRow>>(StringComparer.Ordinal);
            foreach (var kv in sheets)
                tables[kv.Key] = kv.Value.Select(ToRow).ToList();
            edit(tables);
            var copy = new Dictionary<string, IReadOnlyList<DataRow>>(StringComparer.Ordinal);
            foreach (var kv in tables) copy[kv.Key] = kv.Value;
            return new CatalogStagingDocument("classes.xlsx", copy);
        }

        private static Dictionary<string, object> Fields(DataRow row, params string[] keys)
        {
            var map = new Dictionary<string, object>(StringComparer.Ordinal);
            foreach (string key in keys)
            {
                if (row.TryGetRaw(key, out object value)) map[key] = value;
            }
            return map;
        }

        private static string Str(DataRow row, string key)
        {
            Assert.IsTrue(row.TryGetRaw(key, out object value), key);
            return value as string;
        }

        private static int IntOf(DataRow row, string key)
        {
            Assert.IsTrue(row.TryGetRaw(key, out object value), key);
            return Convert.ToInt32(value, CultureInfo.InvariantCulture);
        }

        private static List<string> Entries(DataRow row)
        {
            Assert.IsTrue(row.TryGetRaw("entries", out object value));
            return ((IReadOnlyList<object>)value).Cast<string>().ToList();
        }

        /// <summary>
        /// RD-15 R3-A 수량 권위: 해당 클래스 시작 몬스터 5, 해당 클래스 시작 스킬 2, 공통 시작 스킬 각 1.
        /// PoolDef.entries는 고유 ID만 담으므로 Excel의 kind·classId로 수량을 전개한다.
        /// </summary>
        private static List<string> ExpandOfficialStartDeck(string classCode, IReadOnlyDictionary<string, DataRow> cards, IReadOnlyList<string> entries)
        {
            var deck = new List<string>();
            foreach (string id in entries)
            {
                if (!cards.TryGetValue(id, out DataRow card))
                    throw new InvalidOperationException("시작 덱 카드 정의가 없습니다: " + id);
                string kind = Str(card, "kind");
                string owner = Str(card, "classId");
                int copies;
                if (kind == "Monster" && owner == "CLASS." + classCode) copies = 5;
                else if (kind == "Skill" && owner == "CLASS." + classCode) copies = 2;
                else if (kind == "Skill" && owner == "COM") copies = 1;
                else throw new InvalidOperationException("시작 덱 수량 규칙을 적용할 수 없습니다: " + id);
                for (int i = 0; i < copies; i++) deck.Add(id);
            }
            return deck;
        }

        private static bool ExhaustEffective(DataRow row)
        {
            if (!row.ContainsColumn("exhaust")) return false;
            Assert.IsTrue(row.TryGetRaw("exhaust", out object value), "exhaust");
            Assert.IsTrue(value is bool, "exhaust는 JSON boolean이어야 합니다.");
            return (bool)value;
        }

        [Test]
        public void OfficialClasses_MatchIdsNamesAndPlayableContract()
        {
            var doc = LoadDocument();
            var classes = doc.Tables[SchemaTableNames.ClassDef];
            Assert.AreEqual(4, classes.Count);
            CollectionAssert.AreEqual(PlayableClassIds, classes.Select(r => Str(r, "id")).ToArray());
            CollectionAssert.AreEqual(new[] { "사령술사", "원소술사", "야수", "성자" }, classes.Select(r => Str(r, "displayName")).ToArray());
            Assert.IsTrue(classes.All(r => Str(r, "kind") == "Playable"));
            Assert.IsFalse(classes.Any(r => Str(r, "id") == "CLASS.NEU"));
            foreach (var row in classes)
            {
                Assert.AreEqual(StartDeckSize, IntOf(row, "startDeckSize"));
                Assert.AreEqual(StartCrystal, IntOf(row, "baseCrystal"));
                Assert.AreEqual(SchemaInvariants.HandLimit, IntOf(row, "handLimit"));
                Assert.AreEqual(10, IntOf(row, "handLimit"));
            }
            Assert.AreEqual(80, ClassSelectionFlow.MvpStartHp);
            Assert.AreEqual(3, RuntimePlayer.DefaultMaxCrystal);
            Assert.AreEqual(5, RuntimeDeck.TurnStartDraw);
            Assert.AreEqual(10, RuntimeDeck.HandLimit);
            Assert.AreEqual(10, SchemaInvariants.HandLimit);
            Assert.AreNotEqual(RuntimeDeck.TurnStartDraw, RuntimeDeck.HandLimit);

            var meta = MetaSaveDTO.New();
            meta.UnlockedClasses.AddRange(new[] { "ELE", "BEA", "HOL" });
            var data = StageOneBattleSim.Loaded();
            foreach (string classId in new[] { "NEC", "ELE", "BEA", "HOL" })
            {
                var run = ClassSelectionFlow.TryStartNewRun("IMP038-HAND-" + classId, 38, classId, RunStartProfile.FromMeta(meta)).Run;
                Assert.AreEqual(80, run.CurrentHp);
                Assert.AreEqual(80, run.MaxHp);
                Assert.AreEqual(3, run.StartCrystal);
                Assert.AreEqual(10, run.Deck.Count);
                run.Relics.Clear();
                var battle = RunBattle.Start(run, data);
                battle.StartPlayerTurn();
                Assert.AreEqual(RuntimeDeck.TurnStartDraw, battle.Player.Deck.Hand.Count);
                Assert.AreEqual(5, battle.Player.Deck.Hand.Count);
                Assert.AreEqual(3, battle.Player.CurrentCrystal);
                Assert.LessOrEqual(battle.Player.Deck.Hand.Count, RuntimeDeck.HandLimit);
                battle.CloseSession();
            }

            Assert.IsFalse(ClassSelectionFlow.IsMvpPlayable("NEU"));
            Assert.AreEqual(RunStartStatus.ClassNotPlayable, ClassSelectionFlow.CheckStart("IMP038-NEU", "NEU", RunStartProfile.FromMeta(MetaSaveDTO.New())));
        }

        [Test]
        public void StartCardsAndEffects_MatchOfficialRegistry()
        {
            var doc = LoadDocument();
            var cards = doc.Tables[SchemaTableNames.CardDef].ToDictionary(r => Str(r, "id"), StringComparer.Ordinal);
            Assert.AreEqual(11, cards.Count);
            AssertCard(cards["RD15_C_NEC_SM01"], "해골 병사", "Monster", "CLASS.NEC", 1, "RD15_M_NEC_SM01", null);
            AssertCard(cards["RD15_C_ELE_SM01"], "최하급 원소 정령", "Monster", "CLASS.ELE", 1, "RD15_M_ELE_SM01", null);
            AssertCard(cards["RD15_C_BEA_SM01"], "어린 늑대", "Monster", "CLASS.BEA", 1, "RD15_M_BEA_SM01", null);
            AssertCard(cards["RD15_C_HOL_SM01"], "견습 기사", "Monster", "CLASS.HOL", 1, "RD15_M_HOL_SM01", null);
            AssertCard(cards["RD15_C_NEC_SS01"], "피의 의식", "Skill", "CLASS.NEC", 1, null, "EFF.NEC.BLOOD_MARK");
            AssertCard(cards["RD15_C_ELE_SS01"], "원소 부여", "Skill", "CLASS.ELE", 1, null, "EFF.ELE.IMBUE");
            AssertCard(cards["RD15_C_BEA_SS01"], "성장의 씨앗", "Skill", "CLASS.BEA", 1, null, "EFF.BEA.SEED");
            AssertCard(cards["RD15_C_HOL_SS01"], "신성한 빛", "Skill", "CLASS.HOL", 1, null, "EFF.HOL.LIGHT");
            AssertCard(cards["RD15_C_COM_SS01"], "견제", "Skill", "COM", 1, null, "EFF.DAMAGE.BASE3");
            AssertCard(cards["RD15_C_COM_SS02"], "엄폐", "Skill", "COM", 1, null, "EFF.SHIELD.ALLY4");
            AssertCard(cards["RD15_C_COM_SS03"], "전투 강화", "Skill", "COM", 1, null, "EFF.ATK.ROUND1");
            foreach (var card in cards.Values)
                Assert.IsFalse(ExhaustEffective(card), Str(card, "id"));
            Assert.IsFalse(ExhaustEffective(new DataRow(new Dictionary<string, object>(StringComparer.Ordinal))));
            Assert.IsFalse(ExhaustEffective(new DataRow(new Dictionary<string, object>(StringComparer.Ordinal) { ["exhaust"] = false })));
            Assert.IsTrue(ExhaustEffective(new DataRow(new Dictionary<string, object>(StringComparer.Ordinal) { ["exhaust"] = true })));
            Assert.IsFalse(cards.Keys.Any(id => id.StartsWith("NEC_MON_", StringComparison.Ordinal) || id.StartsWith("REL_", StringComparison.Ordinal)));

            var effects = doc.Tables[SchemaTableNames.EffectDef].ToDictionary(r => Str(r, "id"), StringComparer.Ordinal);
            Assert.AreEqual(7, effects.Count);
            AssertComposite(effects["EFF.NEC.BLOOD_MARK"], "피의 의식", 1);
            AssertComposite(effects["EFF.ELE.IMBUE"], "원소 부여", 8);
            AssertComposite(effects["EFF.BEA.SEED"], "성장의 씨앗", 2);
            AssertComposite(effects["EFF.HOL.LIGHT"], "신성한 빛", 2);
            AssertEffect(effects["EFF.DAMAGE.BASE3"], "견제", "Damage", 3, "EnemyOne", "SkillDamageFormula");
            AssertEffect(effects["EFF.SHIELD.ALLY4"], "엄폐", "Shield", 4, "AllyOne", "ShieldAbsorbAndExpire");
            AssertComposite(effects["EFF.ATK.ROUND1"], "전투 강화", 1);
            Assert.IsFalse(doc.Tables.ContainsKey(SchemaTableNames.AllyMonsterDef));
        }

        [Test]
        public void ValidatedLoader_PreservesCompositeStepOrderAndIntegerTypes()
        {
            const string branch = "{\"target\":\"SelectedLivingAlly\",\"when\":{\"subject\":\"Other\"}," +
                "\"limit\":\"OncePerEntity\",\"steps\":[{\"op\":\"MaxHpAdd\",\"amount\":2,\"duration\":\"EntityOrBattleEnd\"}," +
                "{\"op\":\"AllyAtkAdd\",\"amount\":1,\"duration\":\"EntityOrBattleEnd\"},{\"op\":\"Shield\",\"amount\":2}]}";
            string json = WrapComposite("[" + branch + "]");
            var row = DataSheet.FromJson(SchemaTableNames.EffectDef, json).Rows.Single();
            Assert.IsTrue(row.TryGetRaw("branches", out var raw));
            var other = (IReadOnlyDictionary<string, object>)((IReadOnlyList<object>)raw)[0];
            var steps = ((IReadOnlyList<object>)other["steps"]).Cast<IReadOnlyDictionary<string, object>>().ToArray();
            CollectionAssert.AreEqual(new[] { "MaxHpAdd", "AllyAtkAdd", "Shield" }, steps.Select(s => s["op"]));
            CollectionAssert.AreEqual(new long[] { 2, 1, 2 }, steps.Select(s => s["amount"]));
        }

        [TestCase("1.0", "branches[0].steps[0].amount")]
        [TestCase("true", "branches[0].steps[0].amount")]
        [TestCase("\"1\"", "branches[0].steps[0].amount")]
        [TestCase("null", "branches[0].steps[0].amount")]
        [TestCase("0", "branches[0].steps[0].amount")]
        [TestCase("2147483648", "branches[0].steps[0].amount")]
        public void ValidatedLoader_RejectsInvalidCompositeAmounts(string amount, string field)
        {
            string branch = RoundBranch(amount);
            var input = new[] { new KeyValuePair<string, string>(SchemaTableNames.EffectDef, WrapComposite("[" + branch + "]")) };
            var result = GameDataLoader.LoadValidatedSchema(input, SchemaValidationOptions.StructuralOnly);
            Assert.IsTrue(result.Errors.Any(e => e.RecordId == "EFF.ATK.ROUND1" && e.Field == field));
        }

        [Test]
        public void ValidatedLoader_RejectsOverlappingBranchesAndDuplicateJsonKeys()
        {
            string branch = RoundBranch("1");
            var input = new[] { new KeyValuePair<string, string>(SchemaTableNames.EffectDef, WrapComposite("[" + branch + "," + branch + "]")) };
            var result = GameDataLoader.LoadValidatedSchema(input, SchemaValidationOptions.StructuralOnly);
            Assert.IsTrue(result.Errors.Any(e => e.RecordId == "EFF.ATK.ROUND1" && e.Field == "branches[1].when"));
            Assert.Throws<FormatException>(() => DataSheet.FromJson(SchemaTableNames.EffectDef,
                WrapComposite("[" + RoundBranch("1,\"amount\":2") + "]")));
        }

        [Test]
        public void FullSchema_RejectsRegisteredButUnresolvedEvolutionPath()
        {
            const string branches = "[{\"target\":\"SelectedLivingAlly\",\"when\":{\"subject\":\"UnseededYoungWolf\"}," +
                "\"limit\":\"OncePerEntity\",\"steps\":[{\"op\":\"ActivateEvolution\",\"pathId\":\"EVO.BEA.00\"}]}]";
            var input = new[] { new KeyValuePair<string, string>(SchemaTableNames.EffectDef, WrapComposite(branches)) };
            var result = GameDataLoader.LoadValidatedSchema(input);
            Assert.IsTrue(result.Errors.Any(e => e.Field == "branches[0].steps[0].pathId" &&
                e.ActualOrTargetValue == "EVO.BEA.00" && e.ErrorKind == SchemaErrorKind.MissingReference));
        }

        private static string RoundBranch(string amount) =>
            "{\"target\":\"SelectedLivingAlly\",\"when\":{},\"limit\":\"ActiveSameDefinition\"," +
            "\"steps\":[{\"op\":\"AllyAtkAdd\",\"duration\":\"RoundEnd\",\"amount\":" + amount + "}]}";

        private static string WrapComposite(string branches) =>
            "{\"rows\":[{\"id\":\"EFF.ATK.ROUND1\",\"displayName\":\"전투 강화\",\"kind\":\"Composite\",\"branches\":" + branches + "}]}";

        private static void AssertComposite(DataRow row, string name, int branchCount)
        {
            Assert.AreEqual(name, Str(row, "displayName"));
            Assert.AreEqual("Composite", Str(row, "kind"));
            Assert.IsFalse(row.ContainsColumn("amount"));
            Assert.IsFalse(row.ContainsColumn("sourceFilter"));
            Assert.IsTrue(row.TryGetRaw("branches", out var branches));
            Assert.AreEqual(branchCount, ((IReadOnlyList<object>)branches).Count);
        }

        private static void AssertCard(DataRow row, string name, string kind, string classId, int cost, string monsterId, string effectId)
        {
            Assert.AreEqual(name, Str(row, "displayName"));
            Assert.AreEqual(kind, Str(row, "kind"));
            Assert.AreEqual(classId, Str(row, "classId"));
            Assert.AreEqual(cost, IntOf(row, "cost"));
            if (monsterId == null) Assert.IsFalse(row.ContainsColumn("monsterId"));
            else Assert.AreEqual(monsterId, Str(row, "monsterId"));
            if (effectId == null) Assert.IsFalse(row.ContainsColumn("effectId"));
            else Assert.AreEqual(effectId, Str(row, "effectId"));
        }

        private static void AssertEffect(DataRow row, string name, string kind, int? amount, string target, string source)
        {
            Assert.AreEqual(name, Str(row, "displayName"));
            Assert.AreEqual(kind, Str(row, "kind"));
            Assert.AreEqual("Grant", Str(row, "applicationMode"));
            Assert.AreEqual("CardPlayConfirmed", Str(row, "triggerEvent"));
            Assert.AreEqual(target, Str(row, "targetScope"));
            Assert.AreEqual(source, Str(row, "sourceFilter"));
            if (amount.HasValue) Assert.AreEqual(amount.Value, IntOf(row, "amount"));
            else Assert.IsFalse(row.ContainsColumn("amount"));
        }

        [Test]
        public void StartDecks_HaveTenCardsWithOfficialQuantitiesAndOwnership()
        {
            var doc = LoadDocument();
            var cards = doc.Tables[SchemaTableNames.CardDef].ToDictionary(r => Str(r, "id"), StringComparer.Ordinal);
            var pools = doc.Tables[SchemaTableNames.PoolDef].ToDictionary(r => Str(r, "id"), StringComparer.Ordinal);
            Assert.AreEqual(4, pools.Count);
            foreach (string code in new[] { "NEC", "ELE", "BEA", "HOL" })
            {
                var pool = pools["POOL.START." + code];
                Assert.AreEqual("Card", Str(pool, "kind"));
                var entries = Entries(pool);
                CollectionAssert.AreEqual(
                    new[] { "RD15_C_" + code + "_SM01", "RD15_C_" + code + "_SS01", "RD15_C_COM_SS01", "RD15_C_COM_SS02", "RD15_C_COM_SS03" },
                    entries);
                Assert.AreEqual(entries.Count, entries.Distinct().Count());
                var deck = ExpandOfficialStartDeck(code, cards, entries);
                int startDeckSize = IntOf(doc.Tables[SchemaTableNames.ClassDef].First(r => Str(r, "id") == "CLASS." + code), "startDeckSize");
                Assert.AreEqual(startDeckSize, deck.Count);
                Assert.AreEqual(10, deck.Count);
                Assert.AreEqual(5, deck.Count(id => id == "RD15_C_" + code + "_SM01"));
                Assert.AreEqual(2, deck.Count(id => id == "RD15_C_" + code + "_SS01"));
                Assert.AreEqual(1, deck.Count(id => id == "RD15_C_COM_SS01"));
                Assert.AreEqual(1, deck.Count(id => id == "RD15_C_COM_SS02"));
                Assert.AreEqual(1, deck.Count(id => id == "RD15_C_COM_SS03"));
                Assert.AreEqual(5, deck.Count(id => Str(cards[id], "kind") == "Monster"));
                Assert.AreEqual(5, deck.Count(id => Str(cards[id], "kind") == "Skill"));
                foreach (string id in deck.Distinct())
                {
                    Assert.IsTrue(entries.Contains(id));
                    string owner = Str(cards[id], "classId");
                    Assert.IsTrue(owner == "COM" || owner == "CLASS." + code, id);
                    Assert.IsFalse(id.Contains("_NM") || id.Contains("_TOP") || id.StartsWith("CUR_", StringComparison.Ordinal));
                    string kind = Str(cards[id], "kind");
                    Assert.IsTrue(kind == "Monster" || kind == "Skill");
                }
                foreach (string other in new[] { "NEC", "ELE", "BEA", "HOL" }.Where(c => c != code))
                    Assert.IsFalse(deck.Any(id => id.Contains("_" + other + "_")));
                Assert.AreEqual(10, ClassSelectionFlow.StartDeck(code).Count);
            }
            Assert.IsFalse(pools.ContainsKey("POOL.START.NEU"));

            var foreign = cards.ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.Ordinal);
            Assert.Throws<InvalidOperationException>(() => ExpandOfficialStartDeck("NEC", foreign, new[] { "RD15_C_ELE_SM01" }));
            Assert.Throws<InvalidOperationException>(() => ExpandOfficialStartDeck("NEC", foreign, new[] { "RD15_C_NEC_NM01" }));
        }

        [Test]
        public void StagingValidation_AcceptsOfficialWorkbookAndTracksMonsterReferences()
        {
            var result = CatalogStagingValidator.Validate(new[] { LoadDocument() }, Registry());
            Assert.IsTrue(result.IsValid, string.Join(" | ", result.Errors.Select(e => e.ToString())));
            Assert.IsFalse(result.IsFullOfficialCatalogValidated);
            // IMP-109 (PD-REV-01 A, D-113·D-114): ClassDef.startRelicId 4건(RD17-S01~S04 -> relics.xlsx)이 추가되어 9 -> 13건.
            Assert.AreEqual(13, result.PendingExternalReferences.Count);
            var startRelics = result.PendingExternalReferences.Where(p => p.Field == "startRelicId")
                .OrderBy(p => p.TargetId, StringComparer.Ordinal).ToArray();
            CollectionAssert.AreEqual(new[] { "RD17-S01", "RD17-S02", "RD17-S03", "RD17-S04" }, startRelics.Select(p => p.TargetId).ToArray());
            Assert.IsTrue(startRelics.All(p => p.OwnerDomain == "relics.xlsx" && p.ExpectedKind == StaticContentKind.Relic));
            var pending = result.PendingExternalReferences.Where(p => p.Field == "monsterId")
                .OrderBy(p => p.SourceId, StringComparer.Ordinal).ToArray();
            Assert.AreEqual(4, pending.Length);
            var forms = result.PendingExternalReferences.Where(p => p.Field.EndsWith(".formCardId", StringComparison.Ordinal)).ToArray();
            CollectionAssert.AreEquivalent(new[] { "RD15_C_ELE_NM04", "RD15_C_ELE_NM05", "RD15_C_ELE_NM06", "RD15_C_ELE_NM07" },
                forms.Select(p => p.TargetId));
            Assert.IsTrue(forms.All(p => p.OwnerDomain == "cards-ele.xlsx" && p.ExpectedKind == StaticContentKind.Card));
            var path = result.PendingExternalReferences.Single(p => p.Field.EndsWith(".pathId", StringComparison.Ordinal));
            Assert.AreEqual("EVO.BEA.00", path.TargetId);
            Assert.AreEqual("monsters-bea.xlsx", path.OwnerDomain);
            Assert.AreEqual(StaticContentKind.EvolutionPath, path.ExpectedKind);
            Assert.AreEqual("RD15_C_BEA_SM01", pending[0].SourceId);
            Assert.AreEqual("monsterId", pending[0].Field);
            Assert.AreEqual("RD15_M_BEA_SM01", pending[0].TargetId);
            Assert.AreEqual("monsters-bea.xlsx", pending[0].OwnerDomain);
            Assert.AreEqual("RD15_C_ELE_SM01", pending[1].SourceId);
            Assert.AreEqual("RD15_M_ELE_SM01", pending[1].TargetId);
            Assert.AreEqual("monsters-ele.xlsx", pending[1].OwnerDomain);
            Assert.AreEqual("RD15_C_HOL_SM01", pending[2].SourceId);
            Assert.AreEqual("RD15_M_HOL_SM01", pending[2].TargetId);
            Assert.AreEqual("monsters-hol.xlsx", pending[2].OwnerDomain);
            Assert.AreEqual("RD15_C_NEC_SM01", pending[3].SourceId);
            Assert.AreEqual("RD15_M_NEC_SM01", pending[3].TargetId);
            Assert.AreEqual("monsters-nec.xlsx", pending[3].OwnerDomain);
            Assert.AreEqual("classes.xlsx", CatalogStagingValidator.ResolveRowOwnerDomain(SchemaTableNames.CardDef, "RD15_C_COM_SS01"));
            Assert.AreEqual("classes.xlsx", CatalogStagingValidator.ResolveRowOwnerDomain(SchemaTableNames.EffectDef, "EFF.DAMAGE.BASE3"));
            Assert.AreEqual("monsters-nec.xlsx", CatalogStagingValidator.ResolveRowOwnerDomain(SchemaTableNames.AllyMonsterDef, "RD15_M_NEC_SM01"));
            // IMP-044 이후 상태 C: 공식 카탈로그(OfficialCatalog.xlsx + JSON 16종)가 생성·통합되어 OfficialRequired 검증을 통과한다.
            string officialDir = Path.Combine(FindRepoRoot(), "DarkLegion", "OfficialCatalog");
            string officialXlsx = Path.Combine(FindRepoRoot(), "DarkLegion", "OfficialCatalog.xlsx");
            Assert.IsTrue(Directory.Exists(officialDir));
            Assert.IsTrue(File.Exists(officialXlsx));
            Assert.IsTrue(OfficialCatalogGate.Validate(officialDir, OfficialCatalogGateMode.OfficialRequired).IsSuccess);
        }

        [Test]
        public void StagingValidation_RejectsInvalidReferencesOwnershipAndLegacyIds()
        {
            var registry = Registry();

            var badCard = CatalogStagingValidator.Validate(new[] { Mutate(tables =>
            {
                var pool = tables[SchemaTableNames.PoolDef][0];
                var map = Fields(pool, "id", "displayName", "kind", "entries");
                map["entries"] = new object[] { "RD15_C_NEC_SM01", "RD15_C_NEC_SS01", "RD15_C_COM_SS01", "RD15_C_COM_SS02", "RD15_C_NEC_NM01" };
                tables[SchemaTableNames.PoolDef][0] = new DataRow(map);
            }) }, registry);
            Assert.IsFalse(badCard.IsValid);

            var missingEffect = CatalogStagingValidator.Validate(new[] { Mutate(tables =>
            {
                tables[SchemaTableNames.EffectDef].RemoveAll(r => Str(r, "id") == "EFF.DAMAGE.BASE3");
            }) }, registry);
            Assert.IsFalse(missingEffect.IsValid);

            var missingClass = CatalogStagingValidator.Validate(new[] { Mutate(tables =>
            {
                tables[SchemaTableNames.ClassDef].RemoveAll(r => Str(r, "id") == "CLASS.NEC");
            }) }, registry);
            Assert.IsFalse(missingClass.IsValid);

            var unregistered = CatalogStagingValidator.Validate(new[] { Mutate(tables =>
            {
                var card = tables[SchemaTableNames.CardDef].First(r => Str(r, "id") == "RD15_C_NEC_SM01");
                var map = Fields(card, "id", "displayName", "kind", "classId", "cost", "monsterId", "effectId");
                map["monsterId"] = "RD15_M_NOT_REGISTERED";
                int index = tables[SchemaTableNames.CardDef].FindIndex(r => Str(r, "id") == "RD15_C_NEC_SM01");
                tables[SchemaTableNames.CardDef][index] = new DataRow(map);
            }) }, registry);
            Assert.IsFalse(unregistered.IsValid);

            var wrongKind = CatalogStagingValidator.Validate(new[] { Mutate(tables =>
            {
                var card = tables[SchemaTableNames.CardDef].First(r => Str(r, "id") == "RD15_C_NEC_SS01");
                var map = Fields(card, "id", "displayName", "kind", "classId", "cost", "monsterId", "effectId");
                map["effectId"] = "CLASS.NEC";
                int index = tables[SchemaTableNames.CardDef].FindIndex(r => Str(r, "id") == "RD15_C_NEC_SS01");
                tables[SchemaTableNames.CardDef][index] = new DataRow(map);
            }) }, registry);
            Assert.IsFalse(wrongKind.IsValid);

            var duplicate = CatalogStagingValidator.Validate(new[] { Mutate(tables =>
            {
                tables[SchemaTableNames.ClassDef].Add(tables[SchemaTableNames.ClassDef][0]);
            }) }, registry);
            Assert.IsFalse(duplicate.IsValid);

            var ownership = CatalogStagingValidator.Validate(new[] { Mutate(tables =>
            {
                var card = tables[SchemaTableNames.CardDef][0];
                var map = Fields(card, "id", "displayName", "kind", "classId", "cost", "monsterId", "effectId");
                map["id"] = "RD15_C_NEC_NM01";
                tables[SchemaTableNames.CardDef][0] = new DataRow(map);
            }) }, registry);
            Assert.IsFalse(ownership.IsValid);

            var legacy = CatalogStagingValidator.Validate(new[] { Mutate(tables =>
            {
                var card = tables[SchemaTableNames.CardDef][0];
                var map = Fields(card, "id", "displayName", "kind", "classId", "cost", "monsterId", "effectId");
                map["id"] = "NEC_MON_001";
                tables[SchemaTableNames.CardDef][0] = new DataRow(map);
            }) }, registry);
            Assert.IsFalse(legacy.IsValid);

            var unapproved = CatalogStagingValidator.Validate(new[] { Mutate(tables =>
            {
                var effect = tables[SchemaTableNames.EffectDef][0];
                var map = Fields(effect, "id", "displayName", "kind", "applicationMode", "amount", "triggerEvent", "targetScope", "sourceFilter");
                map["kind"] = "NotAnApprovedKind";
                tables[SchemaTableNames.EffectDef][0] = new DataRow(map);
            }) }, registry);
            Assert.IsFalse(unapproved.IsValid);

            Assert.IsFalse(ValidateClassId(registry, "NEC").IsValid);
            Assert.IsFalse(ValidateClassId(registry, "CLASS.UNKNOWN").IsValid);
            Assert.IsFalse(ValidateClassId(registry, "CLASS.NEU").IsValid);
            Assert.IsFalse(ValidateClassId(registry, "EFF.DAMAGE.BASE3").IsValid);
            Assert.IsFalse(ValidateClassId(registry, "NEC_MON_001").IsValid);
            Assert.IsTrue(ValidateClassId(registry, "COM").IsValid);
            Assert.IsTrue(ValidateClassId(registry, "CLASS.NEC").IsValid);

            var arbitraryHandler = CatalogStagingValidator.Validate(new[] { Mutate(tables =>
            {
                var card = tables[SchemaTableNames.CardDef].First(r => Str(r, "id") == "RD15_C_COM_SS01");
                var map = Fields(card, "id", "displayName", "kind", "classId", "cost", "monsterId", "effectId");
                map["effectId"] = "ElementChoice";
                int index = tables[SchemaTableNames.CardDef].FindIndex(r => Str(r, "id") == "RD15_C_COM_SS01");
                tables[SchemaTableNames.CardDef][index] = new DataRow(map);
            }) }, registry);
            Assert.IsFalse(arbitraryHandler.IsValid);

            var pendingRegistry = Registry();
            pendingRegistry["RD15_C_NEC_NM01"] = StaticContentKind.Card;
            var pendingOtherDomain = CatalogStagingValidator.Validate(new[] { Mutate(tables =>
            {
                var pool = tables[SchemaTableNames.PoolDef][0];
                var map = Fields(pool, "id", "displayName", "kind", "entries");
                map["entries"] = new object[] { "RD15_C_NEC_SM01", "RD15_C_NEC_SS01", "RD15_C_COM_SS01", "RD15_C_COM_SS02", "RD15_C_NEC_NM01" };
                tables[SchemaTableNames.PoolDef][0] = new DataRow(map);
            }) }, pendingRegistry);
            Assert.IsTrue(pendingOtherDomain.IsValid, string.Join(" | ", pendingOtherDomain.Errors.Select(e => e.ToString())));
            Assert.IsTrue(pendingOtherDomain.PendingExternalReferences.Any(p => p.TargetId == "RD15_C_NEC_NM01" && p.OwnerDomain == "cards-nec.xlsx"));

            var missingSkill = CatalogStagingValidator.Validate(new[] { Mutate(tables =>
            {
                tables[SchemaTableNames.EffectDef].RemoveAll(r => Str(r, "id") == "EFF.HOL.LIGHT");
            }) }, registry);
            Assert.IsFalse(missingSkill.IsValid);
        }

        private static CatalogStagingValidationResult ValidateClassId(Dictionary<string, StaticContentKind> registry, string classId)
        {
            return CatalogStagingValidator.Validate(new[] { Mutate(tables =>
            {
                var card = tables[SchemaTableNames.CardDef].First(r => Str(r, "id") == "RD15_C_NEC_SM01");
                var map = Fields(card, "id", "displayName", "kind", "classId", "cost", "monsterId", "effectId");
                map["classId"] = classId;
                int index = tables[SchemaTableNames.CardDef].FindIndex(r => Str(r, "id") == "RD15_C_NEC_SM01");
                tables[SchemaTableNames.CardDef][index] = new DataRow(map);
            }) }, registry);
        }
    }
}
