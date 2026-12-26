using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using DarkLegion.Core;
using NUnit.Framework;

namespace DarkLegion.Tests.EditMode
{
    /// <summary>
    /// IMP-039B (#192) ELE 카드 staging 계약과 RD-18 §6.4 복합 효과 F10~F13.
    /// 기대값은 RD-18 부록 §1·§6(ID·이름·비용·참조·획득 풀·레시피)과 RD-15 R3-C(효과 수치)에서 가져온다.
    /// 거부 사례 표는 tools/test_check_catalog_staging_ele.py와 같다 (C#·Python 검증 결과 일치).
    /// </summary>
    [Category("IMP_039B")]
    public class Imp039bEleCardDataContractTests
    {
        private static readonly string[] ExhaustCards = { "GK04", "GK05", "GK06" };

        private static readonly Dictionary<string, string[]> Recipes = new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            ["EFF.ELE.GK01"] = new[] { "FUS.ELE.01", "FUS.ELE.03", "FUS.ELE.04" },
            ["EFF.ELE.GK02"] = new[] { "FUS.ELE.02", "FUS.ELE.05", "FUS.ELE.06" },
            ["EFF.ELE.GK03"] = new[] { "FUS.ELE.01", "FUS.ELE.02", "FUS.ELE.07" },
            ["EFF.ELE.GK04"] = new[] { "FUS.ELE.01", "FUS.ELE.02", "FUS.ELE.03", "FUS.ELE.04", "FUS.ELE.05", "FUS.ELE.06", "FUS.ELE.07" },
        };

        private static string Fuse(string effectId) =>
            "[{\"target\":\"FusionRecipeSelection\",\"when\":{},\"steps\":[{\"op\":\"Fuse\",\"recipeIds\":[" +
            string.Join(",", Recipes[effectId].Select(r => "\"" + r + "\"")) + "]}]}]";

        private const string Sk03 = "[{\"target\":\"PreSelectedSequence\",\"when\":{},\"steps\":[{\"op\":\"RemoveStatus\",\"to\":\"SelectedEnemy\",\"statusId\":\"STATUS_BURN\",\"maxAmount\":3},{\"op\":\"Shield\",\"to\":\"SelectedAlly\",\"amountPerRemoved\":2}]}]";
        private const string Sk04 = "[{\"target\":\"PreSelectedSequence\",\"when\":{},\"limit\":\"ActiveSameDefinition\",\"steps\":[{\"op\":\"AllyAtkAdd\",\"to\":\"SelectedAlly\",\"amount\":3,\"duration\":\"NextRoundEnd\"},{\"op\":\"ApplyStatus\",\"to\":\"SelectedAlly\",\"statusId\":\"STATUS_BURN\",\"amount\":2}]}]";
        private const string Sk05 = "[{\"target\":\"PreSelectedSequence\",\"when\":{},\"steps\":[{\"op\":\"Damage\",\"to\":\"SelectedEnemy\",\"amount\":6,\"mode\":\"SkillDamageFormula\"},{\"op\":\"Damage\",\"to\":\"RemainingEnemyMonsters\",\"amount\":3,\"mode\":\"SkillDamageFormula\",\"after\":\"Killed\"}]}]";
        private const string Sk07 = "[{\"target\":\"PreSelectedSequence\",\"when\":{\"precondition\":\"SelectedAllyHasStatus\"},\"steps\":[{\"op\":\"RemoveStatus\",\"to\":\"SelectedAlly\",\"statusId\":\"STATUS_BURN\",\"all\":true},{\"op\":\"Shield\",\"to\":\"SelectedAlly\",\"amount\":3}]}]";
        private const string Sk08 = "[{\"target\":\"PreSelectedSequence\",\"when\":{},\"steps\":[{\"op\":\"Draw\",\"to\":\"Player\",\"amount\":1},{\"op\":\"Shield\",\"to\":\"SelectedAlly\",\"amount\":2}]}]";
        private const string Gk08 = "[{\"target\":\"PreSelectedSequence\",\"when\":{\"precondition\":\"LivingAllyFusionResult\"},\"steps\":[{\"op\":\"Damage\",\"to\":\"SelectedEnemy\",\"amount\":7,\"mode\":\"SkillDamageFormula\"},{\"op\":\"ApplyStatus\",\"to\":\"SelectedEnemy\",\"statusId\":\"STATUS_BURN\",\"amount\":2,\"after\":\"Survived\"}]}]";
        private const string Gk05 = "[{\"target\":\"SelectedDiscardFusionMaterial\",\"when\":{},\"steps\":[{\"op\":\"MoveToHand\",\"cardFilter\":\"FusionMaterialMonsterCard\"}]}]";
        private const string Gk06 = "[{\"target\":\"DrawPileTop\",\"when\":{},\"steps\":[{\"op\":\"MoveToHand\",\"cardFilter\":\"FusionMaterialMonsterCard\",\"depth\":3}]}]";

        private static readonly Dictionary<string, string> Composites = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["EFF.ELE.GK01"] = Fuse("EFF.ELE.GK01"), ["EFF.ELE.GK02"] = Fuse("EFF.ELE.GK02"),
            ["EFF.ELE.GK03"] = Fuse("EFF.ELE.GK03"), ["EFF.ELE.GK04"] = Fuse("EFF.ELE.GK04"),
            ["EFF.ELE.SK03"] = Sk03, ["EFF.ELE.SK04"] = Sk04, ["EFF.ELE.SK05"] = Sk05, ["EFF.ELE.SK07"] = Sk07,
            ["EFF.ELE.SK08"] = Sk08, ["EFF.ELE.GK08"] = Gk08, ["EFF.ELE.GK05"] = Gk05, ["EFF.ELE.GK06"] = Gk06,
        };

        // ---------- 공용 도우미 ----------

        private static string RepoRoot()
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
            Assert.Fail("저장소 루트를 찾을 수 없습니다.");
            return null;
        }

        private static Dictionary<string, List<Dictionary<string, object>>> Raw(string file)
        {
            string path = Path.Combine(RepoRoot(), "DarkLegion", "CatalogStaging", file);
            Assert.IsTrue(File.Exists(path), file + " 파일이 없습니다.");
            return Imp038ClassStartDeckDataContractTests.ReadWorkbook(path);
        }

        private static CatalogStagingDocument Document(string file, Action<Dictionary<string, List<Dictionary<string, object>>>> edit = null)
        {
            var sheets = Raw(file);
            edit?.Invoke(sheets);
            var tables = new Dictionary<string, IReadOnlyList<DataRow>>(StringComparer.Ordinal);
            foreach (var kv in sheets)
                tables[kv.Key] = kv.Value.Select(r => new DataRow(new Dictionary<string, object>(r, StringComparer.Ordinal))).ToArray();
            return new CatalogStagingDocument(file, tables);
        }

        private static string AppendixPath() => Path.Combine(RepoRoot(), "docs", "redesign", "RD-18_부록_콘텐츠_ID_등록표.md");

        /// <summary>RD-18 부록에서 정적 ID → 종류를 읽는다 (Python load_official_registry와 같은 규칙, FUS.* 포함).</summary>
        internal static Dictionary<string, StaticContentKind> OfficialRegistry()
        {
            var registry = new Dictionary<string, StaticContentKind>(StringComparer.Ordinal);
            string section = "";
            var code = new Regex("`([^`]+)`");
            foreach (string raw in File.ReadAllLines(AppendixPath()))
            {
                string line = raw.Trim();
                if (line.StartsWith("## ", StringComparison.Ordinal) || line.StartsWith("### ", StringComparison.Ordinal)) { section = line; continue; }
                if (!line.StartsWith("|", StringComparison.Ordinal) || line.StartsWith("|---", StringComparison.Ordinal)) continue;
                string[] cols = line.Trim('|').Split('|').Select(c => c.Trim()).ToArray();
                var m = code.Match(cols[0]);
                if (!m.Success) continue;
                string id = m.Groups[1].Value;
                if (section.StartsWith("## 1.", StringComparison.Ordinal))
                {
                    registry[id] = StaticContentKind.Card;
                    if (cols.Length >= 6)
                        foreach (Match t in code.Matches(cols[5]))
                            if (t.Groups[1].Value.StartsWith("EFF.", StringComparison.Ordinal)) registry[t.Groups[1].Value] = StaticContentKind.Effect;
                }
                else if (section.StartsWith("## 2.", StringComparison.Ordinal))
                    registry[id] = line.Contains("토큰") ? StaticContentKind.Token : StaticContentKind.AllyMonster;
                else if (section.StartsWith("## 3.", StringComparison.Ordinal))
                    registry[id] = StaticContentKind.Enemy;
                else if (section.StartsWith("### 3.1", StringComparison.Ordinal))
                    registry[id] = StaticContentKind.Effect;
                else if (section.StartsWith("### 3.2", StringComparison.Ordinal))
                    registry[id] = id.StartsWith("BP.", StringComparison.Ordinal) ? StaticContentKind.BossPattern : StaticContentKind.Effect;
                // IMP-043B: Python load_official_registry와 같이 전투 편성(§4)을 Encounter로 등록한다 (칸·영혼 감옥 encounterId 보류 추적).
                else if (section.StartsWith("## 4.", StringComparison.Ordinal))
                    registry[id] = StaticContentKind.Encounter;
                else if (section.StartsWith("## 5.", StringComparison.Ordinal))
                    registry[id] = StaticContentKind.Relic;
                else if (section.StartsWith("### 5.1", StringComparison.Ordinal))
                {
                    registry[id] = StaticContentKind.Relic;
                    if (cols.Length >= 2)
                    {
                        var effM = code.Match(cols[1]);
                        if (effM.Success && effM.Groups[1].Value.StartsWith("EFF.", StringComparison.Ordinal))
                            registry[effM.Groups[1].Value] = StaticContentKind.Effect;
                    }
                }
                else if (section.StartsWith("## 6.", StringComparison.Ordinal))
                    registry[id] = id.StartsWith("FUS.", StringComparison.Ordinal) ? StaticContentKind.FusionRecipe : StaticContentKind.EvolutionPath;
                else if (section.StartsWith("## 7.", StringComparison.Ordinal))
                {
                    if (id.StartsWith("CLASS.", StringComparison.Ordinal)) registry[id] = StaticContentKind.Class;
                    else if (id.StartsWith("STATUS_", StringComparison.Ordinal)) registry[id] = StaticContentKind.Status;
                    // IMP-041A: Python load_official_registry와 같이 FD.*를 FloorEffect로 등록한다 (EFF.ENE.L4 floorEffectId 보류 추적).
                    else if (id.StartsWith("FD.", StringComparison.Ordinal)) registry[id] = StaticContentKind.FloorEffect;
                    else if (id.StartsWith("POOL.", StringComparison.Ordinal)) registry[id] = StaticContentKind.Pool;
                    // IMP-043B: Python load_official_registry와 같이 EVT_*를 Event, NODE.*를 MapSlotTemplate로 등록한다 (RD-18 §6.16).
                    else if (id.StartsWith("EVT_", StringComparison.Ordinal)) registry[id] = StaticContentKind.Event;
                    else if (id.StartsWith("NODE.", StringComparison.Ordinal)) registry[id] = StaticContentKind.MapSlotTemplate;
                }
            }
            return registry;
        }

        private sealed class OfficialCard
        {
            public string Name, Kind, Ref, Pool;
            public int Cost;
        }

        private static Dictionary<string, OfficialCard> AppendixEleCards()
        {
            var cards = new Dictionary<string, OfficialCard>(StringComparer.Ordinal);
            string section = "";
            foreach (string raw in File.ReadAllLines(AppendixPath()))
            {
                if (raw.StartsWith("## ", StringComparison.Ordinal)) { section = raw; continue; }
                if (!section.StartsWith("## 1.", StringComparison.Ordinal) || !raw.StartsWith("| `RD15_C_ELE_", StringComparison.Ordinal)) continue;
                string[] cols = raw.Trim().Trim('|').Split('|').Select(c => c.Trim()).ToArray();
                cards[cols[0].Trim('`')] = new OfficialCard
                {
                    Name = cols[1], Kind = cols[3], Cost = int.Parse(cols[4], CultureInfo.InvariantCulture),
                    Ref = cols[5].Trim('`'), Pool = cols[6]
                };
            }
            return cards;
        }

        private static Dictionary<string, Dictionary<string, object>> ById(List<Dictionary<string, object>> rows) =>
            rows.ToDictionary(r => (string)r["id"], StringComparer.Ordinal);

        private static int Int(object value) => Convert.ToInt32(value, CultureInfo.InvariantCulture);

        private static List<string> Strings(object value) => ((IReadOnlyList<object>)value).Cast<string>().ToList();

        private static string ToJson(object value)
        {
            switch (value)
            {
                case null: return "null";
                case string s: return "\"" + s + "\"";
                case bool b: return b ? "true" : "false";
                case IReadOnlyDictionary<string, object> map:
                    return "{" + string.Join(",", map.OrderBy(k => k.Key, StringComparer.Ordinal).Select(k => "\"" + k.Key + "\":" + ToJson(k.Value))) + "}";
                case IReadOnlyList<object> list: return "[" + string.Join(",", list.Select(ToJson)) + "]";
                default: return Convert.ToString(value, CultureInfo.InvariantCulture);
            }
        }

        private static string Canonical(string json) => ToJson(Json.ParseExactIntegers(json));

        private static Dictionary<string, object> Row(Dictionary<string, List<Dictionary<string, object>>> t, string table, string id) =>
            t[table].First(r => (string)r["id"] == id);

        private static void SetBranches(Dictionary<string, List<Dictionary<string, object>>> t, string effectId, string json) =>
            Row(t, "EffectDef", effectId)["branches"] = Json.ParseExactIntegers(json);

        private static IReadOnlyList<DataValidationError> Errors(IEnumerable<CatalogStagingDocument> docs)
        {
            var result = CatalogStagingValidator.Validate(docs.ToList(), OfficialRegistry());
            Assert.IsFalse(result.IsValid, "변형 데이터가 통과했습니다.");
            return result.Errors;
        }

        private static void AssertRejects(Action<Dictionary<string, List<Dictionary<string, object>>>> edit, string recordId, string fieldPrefix)
        {
            var errors = Errors(new[] { Document("cards-ele.xlsx", edit) });
            Assert.IsTrue(errors.Any(e => e.RecordId == recordId && (e.Field ?? "").StartsWith(fieldPrefix, StringComparison.Ordinal)),
                recordId + "." + fieldPrefix + ": " + string.Join(" | ", errors.Select(e => e.ToString())));
        }

        private static void AssertBranchesRejected(string effectId, string json, string fieldPrefix) =>
            AssertRejects(t => SetBranches(t, effectId, json), effectId, fieldPrefix);

        // ---------- 공식 데이터 대조 ----------

        [Test]
        public void CardRows_MatchAppendixIdsNamesCostsAndReferences()
        {
            var official = AppendixEleCards();
            Assert.AreEqual(43, official.Count);
            var start = official.Where(kv => kv.Value.Pool.StartsWith("시작 덱", StringComparison.Ordinal)).Select(kv => kv.Key).ToArray();
            CollectionAssert.AreEquivalent(new[] { "RD15_C_ELE_SM01", "RD15_C_ELE_SS01" }, start);

            var cards = ById(Raw("cards-ele.xlsx")["CardDef"]);
            CollectionAssert.AreEquivalent(official.Keys.Except(start), cards.Keys);
            Assert.AreEqual(41, cards.Count);
            var groups = cards.Keys.GroupBy(k => k.Substring(k.LastIndexOf('_') + 1, 2)).ToDictionary(g => g.Key, g => g.Count());
            CollectionAssert.AreEquivalent(new Dictionary<string, int> { ["NM"] = 15, ["TP"] = 3, ["FS"] = 7, ["SK"] = 8, ["GK"] = 8 }, groups);
            foreach (var kv in cards)
            {
                var expected = official[kv.Key];
                var card = kv.Value;
                string suffix = kv.Key.Substring(kv.Key.LastIndexOf('_') + 1);
                Assert.AreEqual(expected.Name, card["displayName"], kv.Key);
                Assert.AreEqual(expected.Kind, card["kind"], kv.Key);
                Assert.AreEqual(expected.Cost, Int(card["cost"]), kv.Key);
                Assert.AreEqual("CLASS.ELE", card["classId"], kv.Key);
                Assert.IsFalse(card.ContainsKey("effectIds"), kv.Key);
                if ((string)card["kind"] == "Monster")
                {
                    Assert.AreEqual(expected.Ref, card["monsterId"], kv.Key);
                    Assert.IsFalse(card.ContainsKey("effectId"), kv.Key);
                }
                else
                {
                    Assert.IsFalse(card.ContainsKey("monsterId"), kv.Key);
                    Assert.AreEqual(expected.Ref, card["effectId"], kv.Key);
                }
                bool exhaust = card.TryGetValue("exhaust", out object raw) && raw is bool b && b;
                Assert.AreEqual(ExhaustCards.Contains(suffix), exhaust, kv.Key);
            }
        }

        [Test]
        public void EffectRows_MatchRd15R3cAndApprovedShapes()
        {
            var effects = ById(Raw("cards-ele.xlsx")["EffectDef"]);
            Assert.AreEqual(16, effects.Count);
            var single = new Dictionary<string, (string kind, int amount, string scope, string source, string status)>(StringComparer.Ordinal)
            {
                ["EFF.ELE.SK01"] = ("ApplyStatus", 3, "EnemyOne", null, "STATUS_BURN"),
                ["EFF.ELE.SK02"] = ("Shield", 5, "AllyOne", "ShieldAbsorbAndExpire", null),
                ["EFF.ELE.SK06"] = ("ApplyStatus", 2, "AllEnemyMonsters", null, "STATUS_BURN"),
                ["EFF.ELE.GK07"] = ("Shield", 7, "SelectedLivingAllyFusionResult", "ShieldAbsorbAndExpire", null),
            };
            foreach (var kv in single)
            {
                var row = effects[kv.Key];
                Assert.AreEqual(kv.Value.kind, row["kind"], kv.Key);
                Assert.AreEqual(kv.Value.amount, Int(row["amount"]), kv.Key);
                Assert.AreEqual("CardPlayConfirmed", row["triggerEvent"], kv.Key);
                Assert.AreEqual(kv.Value.scope, row["targetScope"], kv.Key);
                Assert.AreEqual(kv.Value.source, row.TryGetValue("sourceFilter", out var src) ? src : null, kv.Key);
                Assert.AreEqual(kv.Value.status, row.TryGetValue("statusId", out var st) ? st : null, kv.Key);
                Assert.IsFalse(row.ContainsKey("branches"), kv.Key);
            }
            foreach (var kv in Composites)
            {
                var row = effects[kv.Key];
                Assert.AreEqual("Composite", row["kind"], kv.Key);
                CollectionAssert.AreEquivalent(new[] { "id", "displayName", "kind", "branches" }, row.Keys, kv.Key);
                Assert.AreEqual(Canonical(kv.Value), ToJson(row["branches"]), kv.Key);
            }
            CollectionAssert.AreEquivalent(single.Keys.Concat(Composites.Keys), effects.Keys);
        }

        [Test]
        public void Pools_FollowAcquisitionColumn_AndStartSkillException()
        {
            var official = AppendixEleCards();
            var pools = ById(Raw("cards-ele.xlsx")["PoolDef"]);
            CollectionAssert.AreEquivalent(new[] { "POOL.CLASS.ELE", "POOL.TOP.ELE" }, pools.Keys);
            var classPool = Strings(pools["POOL.CLASS.ELE"]["entries"]);
            var topPool = Strings(pools["POOL.TOP.ELE"]["entries"]);
            CollectionAssert.AreEquivalent(official.Where(kv => kv.Value.Pool == "클래스 보상" || kv.Value.Pool == "시작 덱·클래스 추가 획득").Select(kv => kv.Key), classPool);
            Assert.AreEqual(32, classPool.Count);
            CollectionAssert.AreEquivalent(official.Where(kv => kv.Value.Pool == "3층 TOP").Select(kv => kv.Key), topPool);
            var fusionOnly = official.Where(kv => kv.Value.Pool == "융합 전용").Select(kv => kv.Key).ToArray();
            Assert.AreEqual(7, fusionOnly.Length);
            CollectionAssert.IsEmpty(fusionOnly.Intersect(classPool.Concat(topPool)));
        }

        // ---------- staging 검증 ----------

        [Test]
        public void StagingValidation_Alone_TracksExactPendingExternals()
        {
            var result = CatalogStagingValidator.Validate(new[] { Document("cards-ele.xlsx") }, OfficialRegistry());
            Assert.IsTrue(result.IsValid, string.Join(" | ", result.Errors.Select(e => e.ToString())));
            var grouped = result.PendingExternalReferences
                .GroupBy(p => Regex.Replace(p.Field, @"\[\d+\]", "[]") + "@" + p.OwnerDomain)
                .ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);
            var expected = new Dictionary<string, int>(StringComparer.Ordinal)
            {
                ["classId@classes.xlsx"] = 41,
                ["monsterId@monsters-ele.xlsx"] = 25,
                ["entries[]@classes.xlsx"] = 1,
                ["statusId@statuses-buffs.xlsx"] = 2,
                ["branches[].steps[].statusId@statuses-buffs.xlsx"] = 4,
                ["branches[].steps[].recipeIds[]@monsters-ele.xlsx"] = 16,
            };
            CollectionAssert.AreEquivalent(expected, grouped);
            Assert.AreEqual(89, result.PendingExternalReferences.Count);
            Assert.IsTrue(result.PendingExternalReferences.Where(p => p.Field.Contains("recipeIds")).All(p => p.ExpectedKind == StaticContentKind.FusionRecipe));
        }

        [Test]
        public void StagingValidation_WithClasses_ResolvesElementTransformCards()
        {
            var classesOnly = CatalogStagingValidator.Validate(new[] { Document("classes.xlsx") }, OfficialRegistry());
            CollectionAssert.AreEquivalent(new[] { "RD15_C_ELE_NM04", "RD15_C_ELE_NM05", "RD15_C_ELE_NM06", "RD15_C_ELE_NM07" },
                classesOnly.PendingExternalReferences.Where(p => p.OwnerDomain == "cards-ele.xlsx").Select(p => p.TargetId));
            var result = CatalogStagingValidator.Validate(new[] { Document("classes.xlsx"), Document("cards-ele.xlsx") }, OfficialRegistry());
            Assert.IsTrue(result.IsValid, string.Join(" | ", result.Errors.Select(e => e.ToString())));
            Assert.IsFalse(result.PendingExternalReferences.Any(p => p.OwnerDomain == "cards-ele.xlsx" || p.OwnerDomain == "classes.xlsx"));
            Assert.AreEqual(classesOnly.PendingExternalReferences.Count - 4 + 25 + 6 + 16, result.PendingExternalReferences.Count);
        }

        [Test]
        public void StagingValidation_WithNecDomains_StaysValid()
        {
            var result = CatalogStagingValidator.Validate(new[]
            {
                Document("classes.xlsx"), Document("cards-nec.xlsx"), Document("monsters-nec.xlsx"), Document("cards-ele.xlsx")
            }, OfficialRegistry());
            Assert.IsTrue(result.IsValid, string.Join(" | ", result.Errors.Select(e => e.ToString())));
        }

        // ---------- F10 융합 레시피 선택 ----------

        [Test]
        public void F10_RejectsRecipeListShape()
        {
            const string prefix = "branches[0].steps[0].recipeIds";
            string gk01 = Fuse("EFF.ELE.GK01");
            AssertBranchesRejected("EFF.ELE.GK01", gk01.Replace("[\"FUS.ELE.01\",\"FUS.ELE.03\",\"FUS.ELE.04\"]", "[]"), prefix);
            AssertBranchesRejected("EFF.ELE.GK01", gk01.Replace("\"FUS.ELE.03\"", "\"FUS.ELE.01\""), prefix);
            AssertBranchesRejected("EFF.ELE.GK01", gk01.Replace("[\"FUS.ELE.01\",\"FUS.ELE.03\",\"FUS.ELE.04\"]", "\"FUS.ELE.01\""), prefix);
            AssertBranchesRejected("EFF.ELE.GK01", gk01.Replace("\"FUS.ELE.03\"", "3"), prefix);
        }

        [Test]
        public void F10_Fix02_RecipeListsMustMatchExactly()
        {
            string[] all = Recipes["EFF.ELE.GK04"];
            foreach (var kv in Recipes)
            {
                var recipes = kv.Value;
                var extra = all.Except(recipes).Take(1).ToArray();
                var variants = new List<string[]>
                {
                    recipes.Take(recipes.Length - 1).ToArray(),
                    recipes.Take(recipes.Length - 1).Concat(extra).ToArray(),
                    recipes.Reverse().ToArray(),
                };
                if (extra.Length > 0) variants.Add(recipes.Concat(extra).ToArray());
                foreach (var bad in variants)
                {
                    string json = "[{\"target\":\"FusionRecipeSelection\",\"when\":{},\"steps\":[{\"op\":\"Fuse\",\"recipeIds\":[" +
                                  string.Join(",", bad.Select(r => "\"" + r + "\"")) + "]}]}]";
                    AssertBranchesRejected(kv.Key, json, "branches[0].steps[0].recipeIds");
                }
            }
        }

        [Test]
        public void F10_RejectsUnregisteredLegacyAndWrongKindRecipes()
        {
            string gk04 = Fuse("EFF.ELE.GK04");
            foreach (string bad in new[] { "FUS.ELE.99", "FUS_004", "RD15_M_ELE_FS01" })
            {
                var errors = Errors(new[] { Document("cards-ele.xlsx", t => SetBranches(t, "EFF.ELE.GK04", gk04.Replace("\"FUS.ELE.07\"", "\"" + bad + "\""))) });
                Assert.IsTrue(errors.Any(e => e.RecordId == "EFF.ELE.GK04" && e.Field == "branches[0].steps[0].recipeIds[6]" && e.ActualOrTargetValue == bad),
                    bad + ": " + string.Join(" | ", errors.Select(e => e.ToString())));
            }
        }

        [Test]
        public void F10_RejectsBranchAndStepShape()
        {
            string gk02 = Fuse("EFF.ELE.GK02");
            AssertBranchesRejected("EFF.ELE.GK02", gk02.Replace("\"when\":{}", "\"when\":{\"subject\":\"Other\"}"), "branches[0].when");
            AssertBranchesRejected("EFF.ELE.GK02", gk02.Replace("\"when\":{}", "\"when\":{},\"limit\":\"ActiveSameDefinition\""), "branches[0].limit");
            AssertBranchesRejected("EFF.ELE.GK02", "[" + gk02.Substring(1, gk02.Length - 2) + "," + gk02.Substring(1, gk02.Length - 2) + "]", "branches");
            AssertBranchesRejected("EFF.ELE.GK02", gk02.Replace("\"op\":\"Fuse\"", "\"op\":\"Fusion\""), "branches[0].steps[0].op");
            AssertBranchesRejected("EFF.ELE.GK02", gk02.Replace("\"op\":\"Fuse\"", "\"op\":\"Fuse\",\"amount\":1"), "branches[0].steps[0]");
            AssertBranchesRejected("EFF.ELE.GK02", gk02.Replace("]}]}]", "]},{\"op\":\"Shield\",\"amount\":1}]}]"), "branches[0].steps");
            AssertRejects(t =>
            {
                var row = Row(t, "EffectDef", "EFF.ELE.GK03");
                row["limitScope"] = "Round"; row["limitCount"] = 1.0; row["successRule"] = "CardMovedToHand";
            }, "EFF.ELE.GK03", "limitScope");
        }

        [Test]
        public void F10_OfficialEffectMustStayFusionFamily() =>
            AssertBranchesRejected("EFF.ELE.GK01", Gk05, "branches");

        // ---------- F11 지정 대상 순차 효과 ----------

        [Test]
        public void F11_RejectsUnapprovedCombinations()
        {
            AssertBranchesRejected("EFF.ELE.SK03", Sk03.Replace("{\"op\":\"Shield\",\"to\":\"SelectedAlly\"", "{\"op\":\"Shield\",\"to\":\"SelectedEnemy\""), "branches[0].steps");
            AssertBranchesRejected("EFF.ELE.SK08", Sk08.Replace("\"op\":\"Draw\"", "\"op\":\"Heal\""), "branches[0].steps");
            AssertBranchesRejected("EFF.ELE.SK08", Sk08.Replace("]}]", ",{\"op\":\"Shield\",\"to\":\"SelectedAlly\",\"amount\":1}]}]"), "branches[0].steps");
            AssertBranchesRejected("EFF.ELE.SK08", Sk08.Replace(",{\"op\":\"Shield\",\"to\":\"SelectedAlly\",\"amount\":2}", ""), "branches[0].steps");
            AssertBranchesRejected("EFF.ELE.SK05", Sk05.Replace("{\"op\":\"Damage\",\"to\":\"SelectedEnemy\",", "{\"op\":\"Damage\","), "branches[0].steps");
        }

        [Test]
        public void F11_AfterOnlyOnSecondStepWithMatchingResult()
        {
            AssertBranchesRejected("EFF.ELE.SK05", Sk05.Replace("\"amount\":6,\"mode\":\"SkillDamageFormula\"", "\"amount\":6,\"mode\":\"SkillDamageFormula\",\"after\":\"Killed\""), "branches[0].steps[0]");
            AssertBranchesRejected("EFF.ELE.SK05", Sk05.Replace("\"Killed\"", "\"Survived\""), "branches[0].steps[1].after");
            AssertBranchesRejected("EFF.ELE.GK08", Gk08.Replace("\"Survived\"", "\"Killed\""), "branches[0].steps[1].after");
            AssertBranchesRejected("EFF.ELE.GK08", Gk08.Replace(",\"after\":\"Survived\"", ""), "branches[0].steps[1]");
            AssertBranchesRejected("EFF.ELE.SK08", Sk08.Replace("\"amount\":2}", "\"amount\":2,\"after\":\"Killed\"}"), "branches[0].steps[1]");
        }

        [Test]
        public void F11_AmountPerRemovedOnlyAfterCappedRemove()
        {
            AssertBranchesRejected("EFF.ELE.SK07", Sk07.Replace("\"amount\":3}", "\"amount\":3,\"amountPerRemoved\":2}"), "branches[0].steps[1]");
            AssertBranchesRejected("EFF.ELE.SK03", Sk03.Replace("\"amountPerRemoved\":2", "\"amount\":2"), "branches[0].steps[1]");
            AssertBranchesRejected("EFF.ELE.SK03", Sk03.Replace("\"amountPerRemoved\":2", "\"amountPerRemoved\":0"), "branches[0].steps[1].amountPerRemoved");
            AssertBranchesRejected("EFF.ELE.SK03", Sk03.Replace("\"maxAmount\":3", "\"maxAmount\":\"3\""), "branches[0].steps[0].maxAmount");
            AssertBranchesRejected("EFF.ELE.SK07", Sk07.Replace("\"all\":true", "\"all\":false"), "branches[0].steps[0].all");
        }

        [Test]
        public void F11_LimitAndNextRoundEndOnlyInAtkShape()
        {
            AssertBranchesRejected("EFF.ELE.SK04", Sk04.Replace("\"limit\":\"ActiveSameDefinition\",", ""), "branches[0].limit");
            AssertBranchesRejected("EFF.ELE.SK04", Sk04.Replace("\"ActiveSameDefinition\"", "\"OncePerEntity\""), "branches[0].limit");
            AssertBranchesRejected("EFF.ELE.SK08", Sk08.Replace("\"when\":{}", "\"when\":{},\"limit\":\"ActiveSameDefinition\""), "branches[0].limit");
            AssertBranchesRejected("EFF.ELE.SK04", Sk04.Replace("\"NextRoundEnd\"", "\"RoundEnd\""), "branches[0].steps[0].duration");
            AssertBranchesRejected("EFF.ELE.SK05", Sk05.Replace("\"amount\":6,", "\"amount\":6,\"duration\":\"NextRoundEnd\","), "branches[0].steps[0]");
        }

        [Test]
        public void F11_PreconditionsDamageModeAndStatusReferences()
        {
            AssertBranchesRejected("EFF.ELE.SK07", Sk07.Replace("{\"precondition\":\"SelectedAllyHasStatus\"}", "{}"), "branches[0].when");
            AssertBranchesRejected("EFF.ELE.GK08", Gk08.Replace("LivingAllyFusionResult", "SelectedAllyHasStatus"), "branches[0].when");
            AssertBranchesRejected("EFF.ELE.SK05", Sk05.Replace("\"when\":{}", "\"when\":{\"precondition\":\"LivingAllyFusionResult\"}"), "branches[0].when");
            AssertBranchesRejected("EFF.ELE.SK05", Sk05.Replace("\"amount\":6,\"mode\":\"SkillDamageFormula\"", "\"amount\":6,\"mode\":\"FixedShieldable\""), "branches[0].steps[0].mode");
            AssertBranchesRejected("EFF.ELE.GK08", Gk08.Replace("\"amount\":7,\"mode\":\"SkillDamageFormula\"", "\"amount\":7"), "branches[0].steps[0]");
            AssertBranchesRejected("EFF.ELE.SK04", Sk04.Replace("\"statusId\":\"STATUS_BURN\"", "\"statusId\":\"STATUS_NOPE\""), "branches[0].steps[1].statusId");
            AssertBranchesRejected("EFF.ELE.SK03", Sk03.Replace("\"statusId\":\"STATUS_BURN\"", "\"statusId\":\"RD15_C_ELE_NM01\""), "branches[0].steps[0].statusId");
        }

        // ---------- F12·F13 카드 이동 (FIX-01) ----------

        [Test]
        public void F12F13AndF7Filters_DoNotMix()
        {
            AssertBranchesRejected("EFF.ELE.GK05", Gk05.Replace("FusionMaterialMonsterCard", "OriginalMonsterCard"), "branches[0].steps[0].cardFilter");
            AssertBranchesRejected("EFF.ELE.GK06", Gk06.Replace("FusionMaterialMonsterCard", "OriginalMonsterCard"), "branches[0].steps[0].cardFilter");
            AssertRejects(t =>
            {
                SetBranches(t, "EFF.ELE.GK05", Gk05.Replace("SelectedDiscardFusionMaterial", "SelectedDiscardCard"));
                var row = Row(t, "EffectDef", "EFF.ELE.GK05");
                row["limitScope"] = "Round"; row["limitCount"] = 1.0; row["successRule"] = "CardMovedToHand";
            }, "EFF.ELE.GK05", "branches[0].steps[0].cardFilter");
        }

        [Test]
        public void F12_RejectsRootLimitsDepthAndBranchLimit()
        {
            AssertRejects(t =>
            {
                var row = Row(t, "EffectDef", "EFF.ELE.GK05");
                row["limitScope"] = "Round"; row["limitCount"] = 1.0; row["successRule"] = "CardMovedToHand";
            }, "EFF.ELE.GK05", "limitScope");
            AssertBranchesRejected("EFF.ELE.GK05", Gk05.Replace("\"FusionMaterialMonsterCard\"", "\"FusionMaterialMonsterCard\",\"depth\":3"), "branches[0].steps[0]");
            AssertBranchesRejected("EFF.ELE.GK05", Gk05.Replace("\"when\":{}", "\"when\":{},\"limit\":\"ActiveSameDefinition\""), "branches[0].limit");
            AssertBranchesRejected("EFF.ELE.GK05", Gk05.Replace("\"op\":\"MoveToHand\"", "\"op\":\"Draw\""), "branches[0].steps[0].op");
        }

        [Test]
        public void F13_DepthMustBeExactlyIntegerThree()
        {
            foreach (string bad in new[] { "0", "1", "2", "4", "10", "\"3\"", "3.0", "3.5", "true", "null", "[3]" })
                AssertBranchesRejected("EFF.ELE.GK06", Gk06.Replace("\"depth\":3", "\"depth\":" + bad), "branches[0].steps[0].depth");
            AssertBranchesRejected("EFF.ELE.GK06", Gk06.Replace(",\"depth\":3", ""), "branches[0].steps[0].depth");
        }

        // ---------- 카드 유형·클래스 권한 (FIX-05) ----------

        [Test]
        public void SkillComposites_OnlyFromSkillCardSoleEffectId()
        {
            AssertRejects(t =>
            {
                var card = Row(t, "CardDef", "RD15_C_ELE_GK01");
                card.Remove("effectId");
                card["effectIds"] = new List<object> { "Fusion", "EFF.ELE.GK01" };
            }, "RD15_C_ELE_GK01", "effectIds[1]");
            AssertRejects(t =>
            {
                var card = Row(t, "CardDef", "RD15_C_ELE_GK05");
                card.Remove("effectId");
                card["effectIds"] = new List<object> { "Sacrifice", "EFF.ELE.GK05" };
            }, "RD15_C_ELE_GK05", "effectIds[1]");
            AssertRejects(t => Row(t, "CardDef", "RD15_C_ELE_NM01")["effectId"] = "EFF.ELE.SK03", "RD15_C_ELE_NM01", "effectId");
            AssertRejects(t => Row(t, "CardDef", "RD15_C_ELE_GK06")["effectIds"] = new List<object> { "EFF.ELE.GK06", "EFF.ELE.SK01" }, "RD15_C_ELE_GK06", "effectIds[0]");
        }

        [Test]
        public void OtherClassCardsAndMonsters_CannotReferenceEleSkillComposites()
        {
            var nec = Document("cards-nec.xlsx", t => Row(t, "CardDef", "RD15_C_NEC_SK01")["effectId"] = "EFF.ELE.GK01");
            var errors = Errors(new[] { nec, Document("cards-ele.xlsx") });
            Assert.IsTrue(errors.Any(e => e.RecordId == "RD15_C_NEC_SK01" && e.Field == "effectId" && e.Reason.Contains("CLASS.ELE")),
                string.Join(" | ", errors.Select(e => e.ToString())));
            Assert.IsTrue(errors.Any(e => e.RecordId == "RD15_C_NEC_SK01" && e.Field == "effectId" && e.Reason.Contains("Fusion")),
                string.Join(" | ", errors.Select(e => e.ToString())));

            var monsters = Document("monsters-nec.xlsx", t => Row(t, "AllyMonsterDef", "RD15_M_NEC_NM01")["effectId"] = "EFF.ELE.GK05");
            errors = Errors(new[] { monsters, Document("cards-ele.xlsx") });
            Assert.IsTrue(errors.Any(e => e.RecordId == "RD15_M_NEC_NM01" && e.Field == "effectId" && e.Reason.Contains("스킬 카드")),
                string.Join(" | ", errors.Select(e => e.ToString())));
        }

        [Test]
        public void FuseStep_IsFusionClassAbility()
        {
            DataRow Composite(string json) => new DataRow(new Dictionary<string, object>(StringComparer.Ordinal)
            {
                ["id"] = "X", ["displayName"] = "x", ["kind"] = "Composite", ["branches"] = Json.ParseExactIntegers(json)
            });
            CollectionAssert.AreEqual(new[] { ClassAbility.Fusion }, CompositeEffectSchema.StepAbilities(Composite(Composites["EFF.ELE.GK04"])).ToArray());
            Assert.IsTrue(ClassAbilityRules.Allows("ELE", ClassAbility.Fusion));
            Assert.IsTrue(ClassAbilityRules.Allows("NEU", ClassAbility.Fusion));
            Assert.IsFalse(ClassAbilityRules.Allows("NEC", ClassAbility.Fusion));
            foreach (string json in new[] { Sk03, Sk04, Gk05, Gk06 })
                CollectionAssert.IsEmpty(CompositeEffectSchema.StepAbilities(Composite(json)).ToArray());
        }

        // ---------- F1~F9 보존 ----------

        [Test]
        public void NewVocabulary_StaysOutOfExistingFamilies()
        {
            void NecRejects(string effectId, string json, string prefix)
            {
                var errors = Errors(new[] { Document("cards-nec.xlsx", t => SetBranches(t, effectId, json)) });
                Assert.IsTrue(errors.Any(e => e.RecordId == effectId && (e.Field ?? "").StartsWith(prefix, StringComparison.Ordinal)),
                    effectId + ": " + string.Join(" | ", errors.Select(e => e.ToString())));
            }
            NecRejects("EFF.NEC.GK07", "[{\"target\":\"OtherLivingAllies\",\"when\":{},\"limit\":\"ActiveSameDefinition\",\"steps\":[{\"op\":\"AllyAtkAdd\",\"to\":\"SelectedAlly\",\"amount\":1,\"duration\":\"NextRoundEnd\"}]}]", "branches[0].steps[0]");
            NecRejects("EFF.NEC.SK07", "[{\"target\":\"SelectedDiscardCard\",\"when\":{},\"steps\":[{\"op\":\"MoveToHand\",\"cardFilter\":\"OriginalMonsterCard\",\"depth\":3}]}]", "branches[0].steps[0]");
            NecRejects("EFF.NEC.SK03", "[{\"target\":\"LockedEnemyMonsters\",\"when\":{\"lockedCount\":\"One\"},\"steps\":[{\"op\":\"RemoveStatus\",\"statusId\":\"STATUS_POISON\",\"amount\":1}]}," +
                                       "{\"target\":\"LockedEnemyMonsters\",\"when\":{\"lockedCount\":\"TwoOrMore\"},\"steps\":[{\"op\":\"ApplyStatus\",\"statusId\":\"STATUS_POISON\",\"amount\":2}]}]", "branches[0].steps[0].op");
            NecRejects("EFF.NEC.GK08", "[{\"target\":\"AllySlots\",\"when\":{},\"steps\":[{\"op\":\"Fuse\",\"recipeIds\":[\"FUS.ELE.01\"]}]}]", "branches[0].steps[0].op");
            const string mixed = "[{\"target\":\"PreSelectedSequence\",\"when\":{},\"steps\":[{\"op\":\"Draw\",\"to\":\"Player\",\"amount\":1},{\"op\":\"Shield\",\"to\":\"SelectedAlly\",\"amount\":2}]}," +
                                 "{\"target\":\"SelectedLivingAlly\",\"when\":{},\"limit\":\"ActiveSameDefinition\",\"steps\":[{\"op\":\"AllyAtkAdd\",\"amount\":1,\"duration\":\"RoundEnd\"}]}]";
            AssertBranchesRejected("EFF.ELE.SK08", mixed, "branches");
        }

        // ---------- 전체 스키마 검증기 (DataSchemaValidator) ----------

        private static string EffectJson(string id, string branchesJson) =>
            "{\"rows\":[{\"id\":\"" + id + "\",\"displayName\":\"x\",\"kind\":\"Composite\",\"branches\":" + branchesJson + "}]}";

        private static IReadOnlyList<DataValidationError> FullErrors(params (string table, string json)[] tables) =>
            GameDataLoader.LoadValidatedSchema(tables.Select(t => new KeyValuePair<string, string>(t.table, t.json)).ToArray(),
                SchemaValidationOptions.StructuralOnly).Errors;

        [Test]
        public void FullSchema_AcceptsEleFamiliesStructurally()
        {
            foreach (var kv in Composites)
            {
                var shape = FullErrors((SchemaTableNames.EffectDef, EffectJson(kv.Key, kv.Value)))
                    .Where(e => e.RecordId == kv.Key && e.ErrorKind == SchemaErrorKind.RuleInvariantViolation).ToArray();
                CollectionAssert.IsEmpty(shape, kv.Key + ": " + string.Join(" | ", shape.Select(e => e.ToString())));
            }
            var bad = FullErrors((SchemaTableNames.EffectDef, EffectJson("EFF.ELE.GK06", Gk06.Replace("\"depth\":3", "\"depth\":2"))));
            Assert.IsTrue(bad.Any(e => e.RecordId == "EFF.ELE.GK06" && e.Field == "branches[0].steps[0].depth"), string.Join(" | ", bad.Select(e => e.ToString())));
        }

        [Test]
        public void FullSchema_RejectsSkillCompositeOutsideSkillCardSoleEffectId()
        {
            string effect = EffectJson("EFF.ELE.SK03", Sk03);
            string Card(string kind, string effects) =>
                "{\"rows\":[{\"id\":\"CARD.X\",\"displayName\":\"x\",\"kind\":\"" + kind + "\",\"classId\":\"CLASS.ELE\",\"cost\":1," + effects + "}]}";
            bool Rejected(IReadOnlyList<DataValidationError> errors, string recordId) =>
                errors.Any(e => e.RecordId == recordId && e.ActualOrTargetValue == "EFF.ELE.SK03" && e.ErrorKind == SchemaErrorKind.RuleInvariantViolation);

            Assert.IsFalse(Rejected(FullErrors((SchemaTableNames.EffectDef, effect), (SchemaTableNames.CardDef, Card("Skill", "\"effectId\":\"EFF.ELE.SK03\""))), "CARD.X"));
            Assert.IsTrue(Rejected(FullErrors((SchemaTableNames.EffectDef, effect), (SchemaTableNames.CardDef, Card("Skill", "\"effectIds\":[\"Sacrifice\",\"EFF.ELE.SK03\"]"))), "CARD.X"));
            Assert.IsTrue(Rejected(FullErrors((SchemaTableNames.EffectDef, effect), (SchemaTableNames.CardDef, Card("Monster", "\"monsterId\":\"M.X\",\"effectId\":\"EFF.ELE.SK03\""))), "CARD.X"));
            string monster = "{\"rows\":[{\"id\":\"M.X\",\"displayName\":\"x\",\"kind\":\"Normal\",\"classId\":\"CLASS.ELE\",\"hp\":5,\"atk\":1,\"def\":0,\"effectId\":\"EFF.ELE.SK03\"}]}";
            Assert.IsTrue(Rejected(FullErrors((SchemaTableNames.EffectDef, effect), (SchemaTableNames.AllyMonsterDef, monster)), "M.X"));
        }

        // ---------- PM-FIX-01: 클래스 카드 도메인 효과 소유권 (RD-18 §6.2·§6.4, staging·전체 카탈로그 공통) ----------

        private static readonly string[] NonEleCardClasses = { "CLASS.NEC", "CLASS.BEA", "CLASS.HOL", "COM", "CLASS.NEU" };
        private static readonly string[] NonNecCardClasses = { "CLASS.ELE", "CLASS.BEA", "CLASS.HOL", "COM", "CLASS.NEU" };

        private static string Dump(IEnumerable<DataValidationError> errors) => string.Join(" | ", errors.Select(e => e.ToString()));

        private static bool OwnershipError(IEnumerable<DataValidationError> errors, string recordId, string field, string effectId, string ownerClass) =>
            errors.Any(e => e.RecordId == recordId && e.Field == field && e.ActualOrTargetValue == effectId &&
                            e.ErrorKind == SchemaErrorKind.RuleInvariantViolation && e.Reason.Contains("'" + effectId + "'는 " + ownerClass + " 카드만"));

        private static bool FusionAbilityError(IEnumerable<DataValidationError> errors, string recordId) =>
            errors.Any(e => e.RecordId == recordId && e.Reason.Contains("전용 능력 'Fusion'"));

        private static IReadOnlyList<DataValidationError> StagingErrors(params CatalogStagingDocument[] docs) =>
            CatalogStagingValidator.Validate(docs.ToList(), OfficialRegistry()).Errors;

        /// <summary>공식 EffectDef 행 하나와 그 효과를 참조하는 최소 스킬 카드로 전체 카탈로그(DataSchemaValidator)를 검증한다.</summary>
        private static IReadOnlyList<DataValidationError> FullCardErrors(string file, string effectId, string classId, bool afterSacrifice)
        {
            var effect = Raw(file)["EffectDef"].First(r => (string)r["id"] == effectId);
            var card = new Dictionary<string, object>(StringComparer.Ordinal)
            {
                ["id"] = "CARD.X", ["displayName"] = "x", ["kind"] = "Skill", ["classId"] = classId, ["cost"] = 1,
            };
            if (afterSacrifice) card["effectIds"] = new List<object> { "Sacrifice", effectId };
            else card["effectId"] = effectId;
            return FullErrors((SchemaTableNames.EffectDef, "{\"rows\":[" + ToJson(effect) + "]}"),
                              (SchemaTableNames.CardDef, "{\"rows\":[" + ToJson(card) + "]}"));
        }

        [TestCase("GK01")] // F10
        [TestCase("SK03")] // F11
        [TestCase("GK05")] // F12
        [TestCase("GK06")] // F13
        public void FullSchema_EleSkillCompositesOnlyForEleCards(string suffix)
        {
            string effectId = "EFF.ELE." + suffix;
            var ele = FullCardErrors("cards-ele.xlsx", effectId, "CLASS.ELE", false);
            Assert.IsFalse(OwnershipError(ele, "CARD.X", "effectId", effectId, "CLASS.ELE"), Dump(ele));
            Assert.IsFalse(FusionAbilityError(ele, "CARD.X"), Dump(ele));
            foreach (string classId in NonEleCardClasses)
            {
                var errors = FullCardErrors("cards-ele.xlsx", effectId, classId, false);
                Assert.IsTrue(OwnershipError(errors, "CARD.X", "effectId", effectId, "CLASS.ELE"), classId + ": " + Dump(errors));
                // F10: 융합 능력 오류와 별개로 소유권 오류가 나야 한다. NEU는 융합 능력이 있어도 ELE 효과를 쓸 수 없다.
                if (suffix == "GK01")
                    Assert.AreEqual(classId != "CLASS.NEU", FusionAbilityError(errors, "CARD.X"), classId + ": " + Dump(errors));
            }
        }

        [TestCase("SK03", "effectId")]     // F6
        [TestCase("SK07", "effectId")]     // F7
        [TestCase("GK06", "effectIds[1]")] // F8 Sacrifice 결합
        [TestCase("GK08", "effectId")]     // F8 단독
        [TestCase("GK07", "effectIds[1]")] // F9 Sacrifice 결합
        public void FullSchema_NecClassEffectsOnlyForNecCards(string suffix, string field)
        {
            string effectId = "EFF.NEC." + suffix;
            bool afterSacrifice = field != "effectId";
            var nec = FullCardErrors("cards-nec.xlsx", effectId, "CLASS.NEC", afterSacrifice);
            Assert.IsFalse(OwnershipError(nec, "CARD.X", field, effectId, "CLASS.NEC"), Dump(nec));
            foreach (string classId in NonNecCardClasses)
            {
                var errors = FullCardErrors("cards-nec.xlsx", effectId, classId, afterSacrifice);
                Assert.IsTrue(OwnershipError(errors, "CARD.X", field, effectId, "CLASS.NEC"), classId + ": " + Dump(errors));
            }
        }

        [Test]
        public void FullSchema_OwnershipLeavesHandlerStartCommonAndMonsterEffects()
        {
            // HandlerId, 시작 효과(classes.xlsx 소유), 공용 효과, 몬스터 도메인 효과는 클래스 카드 도메인 소유 규칙의 대상이 아니다.
            string cards = "{\"rows\":[" +
                "{\"id\":\"CARD.A\",\"displayName\":\"a\",\"kind\":\"Skill\",\"classId\":\"COM\",\"cost\":1,\"effectId\":\"EFF.COM.X\"}," +
                "{\"id\":\"CARD.B\",\"displayName\":\"b\",\"kind\":\"Skill\",\"classId\":\"CLASS.ELE\",\"cost\":0,\"effectId\":\"EFF.ELE.IMBUE\"}," +
                "{\"id\":\"CARD.C\",\"displayName\":\"c\",\"kind\":\"Skill\",\"classId\":\"CLASS.NEC\",\"cost\":1,\"effectIds\":[\"Sacrifice\",\"EFF.MON.NEC.NM12\"]}," +
                "{\"id\":\"CARD.D\",\"displayName\":\"d\",\"kind\":\"Skill\",\"classId\":\"CLASS.ELE\",\"cost\":1,\"effectId\":\"Fusion\"}]}";
            var errors = FullErrors((SchemaTableNames.CardDef, cards));
            CollectionAssert.IsEmpty(errors.Where(e => e.Reason.Contains("카드만 사용할 수 있습니다")).ToArray(), Dump(errors));
        }

        [TestCase("EFF.ELE.GK01", "CLASS.ELE")]
        [TestCase("EFF.ELE.SK03", "CLASS.ELE")]
        [TestCase("EFF.NEC.SK07", "CLASS.NEC")]
        [TestCase("EFF.BEA.SK01", "CLASS.BEA")]
        [TestCase("EFF.HOL.SK01", "CLASS.HOL")]
        [TestCase("Sacrifice", null)]
        [TestCase("Fusion", null)]
        [TestCase("EFF.ELE.IMBUE", null)]     // 시작 효과 (classes.xlsx 소유)
        [TestCase("EFF.COM.X", "COM")]        // 공용 카드 효과 (IMP-039E FIX-05: COM 카드 전용)
        [TestCase("EFF.CUR_001", "CUR")]      // 저주 카드 효과 (IMP-039E FIX-05: CUR 카드 전용)
        [TestCase("EFF.MON.NEC.NM12", null)]  // 몬스터 도메인 효과 (IMP-040A 규칙이 따로 검사)
        [TestCase("EFF.RELIC.N01", null)]
        [TestCase("NEC_ACT_001", null)]       // 레거시 ID
        public void RequiredCardClassForEffect_IsSharedClassCardDomainRule(string effectId, string expected) =>
            Assert.AreEqual(expected, CatalogStagingValidator.RequiredCardClassForEffect(effectId));

        [TestCase("GK01")] // F10
        [TestCase("SK03")] // F11
        [TestCase("GK05")] // F12
        [TestCase("GK06")] // F13
        public void Staging_EleSkillCompositesOnlyForEleCards(string suffix)
        {
            string cardId = "RD15_C_ELE_" + suffix, effectId = "EFF.ELE." + suffix;
            var ele = StagingErrors(Document("cards-ele.xlsx"));
            Assert.IsFalse(OwnershipError(ele, cardId, "effectId", effectId, "CLASS.ELE"), Dump(ele));
            foreach (string classId in NonEleCardClasses)
            {
                var errors = Errors(new[] { Document("cards-ele.xlsx", t => Row(t, "CardDef", cardId)["classId"] = classId) });
                Assert.IsTrue(OwnershipError(errors, cardId, "effectId", effectId, "CLASS.ELE"), classId + ": " + Dump(errors));
                // staging은 NEU 카드 자체도 거부한다(classId). 소유권 오류와 별개로 검사한다.
                Assert.AreEqual(classId == "CLASS.NEU", errors.Any(e => e.RecordId == cardId && e.Field == "classId" && e.Reason.Contains("CLASS.NEU")),
                    classId + ": " + Dump(errors));
                if (suffix == "GK01")
                    Assert.AreEqual(classId != "CLASS.NEU", FusionAbilityError(errors, cardId), classId + ": " + Dump(errors));
            }
        }

        [TestCase("SK03", "effectId")]     // F6
        [TestCase("SK07", "effectId")]     // F7
        [TestCase("GK06", "effectIds[1]")] // F8 Sacrifice 결합
        [TestCase("GK08", "effectId")]     // F8 단독
        [TestCase("GK07", "effectIds[1]")] // F9 Sacrifice 결합
        public void Staging_NecClassEffectsOnlyForNecCards(string suffix, string field)
        {
            string cardId = "RD15_C_NEC_" + suffix, effectId = "EFF.NEC." + suffix;
            var nec = StagingErrors(Document("cards-nec.xlsx"), Document("monsters-nec.xlsx"));
            Assert.IsFalse(OwnershipError(nec, cardId, field, effectId, "CLASS.NEC"), Dump(nec));
            foreach (string classId in NonNecCardClasses)
            {
                var errors = Errors(new[] { Document("cards-nec.xlsx", t => Row(t, "CardDef", cardId)["classId"] = classId), Document("monsters-nec.xlsx") });
                Assert.IsTrue(OwnershipError(errors, cardId, field, effectId, "CLASS.NEC"), classId + ": " + Dump(errors));
            }
        }
    }
}
